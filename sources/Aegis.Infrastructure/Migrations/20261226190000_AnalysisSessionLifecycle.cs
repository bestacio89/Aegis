using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aegis.Infrastructure.Migrations;

/// <summary>Adds durable lifecycle state to persisted analysis sessions.</summary>
public partial class AnalysisSessionLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Status", table: "Reports", type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "LegacyUnknown");
        migrationBuilder.AddColumn<DateTime>(name: "CompletedAt", table: "Reports", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(name: "FailureMessage", table: "Reports", type: "text", nullable: true);

        migrationBuilder.Sql("""
            DO $$
            DECLARE report_record RECORD;
            BEGIN
                FOR report_record IN SELECT "Id", "ReportJson" FROM "Reports" LOOP
                    IF NULLIF(BTRIM(report_record."ReportJson"), '') IS NULL THEN
                        UPDATE "Reports" SET "Status" = 'LegacyUnknown' WHERE "Id" = report_record."Id";
                    ELSE
                        BEGIN
                            IF jsonb_typeof(report_record."ReportJson"::jsonb) = 'object' THEN
                                UPDATE "Reports" SET "Status" = 'Completed' WHERE "Id" = report_record."Id";
                            ELSE
                                UPDATE "Reports" SET "Status" = 'LegacyUnknown' WHERE "Id" = report_record."Id";
                            END IF;
                        EXCEPTION WHEN others THEN
                            UPDATE "Reports" SET "Status" = 'LegacyUnknown' WHERE "Id" = report_record."Id";
                        END;
                    END IF;
                END LOOP;
            END $$;
            """);

        migrationBuilder.CreateIndex(name: "IX_Reports_Status_ScanDate", table: "Reports", columns: new[] { "Status", "ScanDate" });
        migrationBuilder.CreateIndex(name: "IX_Reports_ProjectPath_Status_ScanDate", table: "Reports", columns: new[] { "ProjectPath", "Status", "ScanDate" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Reports_ProjectPath_Status_ScanDate", table: "Reports");
        migrationBuilder.DropIndex(name: "IX_Reports_Status_ScanDate", table: "Reports");
        migrationBuilder.DropColumn(name: "CompletedAt", table: "Reports");
        migrationBuilder.DropColumn(name: "FailureMessage", table: "Reports");
        migrationBuilder.DropColumn(name: "Status", table: "Reports");
    }
}
