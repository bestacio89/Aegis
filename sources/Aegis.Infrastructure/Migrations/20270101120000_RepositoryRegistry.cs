using Aegis.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Aegis.Infrastructure.Migrations;

/// <summary>Adds the durable local repository registry.</summary>
[DbContext(typeof(AegisDbContext))]
[Migration("20270101120000_RepositoryRegistry")]
public partial class RepositoryRegistry : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Repositories",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                IdentityKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IdentityPath = table.Column<string>(type: "text", nullable: false),
                WorkingTreePath = table.Column<string>(type: "text", nullable: true),
                GitDirectoryPath = table.Column<string>(type: "text", nullable: false),
                CommonGitDirectoryPath = table.Column<string>(type: "text", nullable: false),
                IsBare = table.Column<bool>(type: "boolean", nullable: false),
                IsLinkedWorktree = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                FirstDiscoveredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastDiscoveredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DateCreated = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastModifiedDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false),
                LastModifiedBy = table.Column<string>(type: "text", nullable: true),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                DateDeleted = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeletedBy = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Repositories", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Repositories_IdentityKey",
            table: "Repositories",
            column: "IdentityKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Repositories_Status_LastDiscoveredAt",
            table: "Repositories",
            columns: new[] { "Status", "LastDiscoveredAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Repositories");
    }
}
