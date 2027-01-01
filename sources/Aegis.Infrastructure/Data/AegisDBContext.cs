using Franz.Common.EntityFramework;
using Franz.Common.EntityFramework.Auditing;
using Franz.Common.EntityFramework.Configuration;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Infrastructure.Data;

public sealed class AegisDbContext : DbContextBase
{
    private readonly ILogger<AegisDbContext> _logger;

    public DbSet<ReportEntity> Reports => Set<ReportEntity>();
    public DbSet<RuleResultEntity> RuleResults => Set<RuleResultEntity>();
    public DbSet<RepositoryEntity> Repositories => Set<RepositoryEntity>();

    public AegisDbContext(
        DbContextOptions<AegisDbContext> options,
        IDispatcher dispatcher,
        ILogger<AegisDbContext> logger,
        IOptions<DatabaseOptions> databaseOptions,
        IOptions<MultiTenancyOptions> multiTenancyOptions,
        ICurrentUserService? currentUser = null)
        : base(options, dispatcher, currentUser, tenantContextAccessor: null, databaseOptions, multiTenancyOptions)
    {
        _logger = logger;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ReportEntity>(entity =>
        {
            entity.ToTable("Reports");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ProjectName).HasMaxLength(250).IsRequired();
            entity.Property(x => x.Language).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Framework).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ReportJson).HasColumnType("text");
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(x => x.CompletedAt).HasColumnType("timestamp with time zone");
            entity.Property(x => x.FailureMessage).HasColumnType("text");
            entity.HasIndex(x => new { x.Status, x.ScanDate });
            entity.HasIndex(x => new { x.ProjectPath, x.Status, x.ScanDate });
            entity.Property(x => x.HealthIndex).HasPrecision(5, 2);
            entity.Property(x => x.WeightedCompliance).HasPrecision(5, 2);
            entity.HasMany(x => x.RuleResults)
                .WithOne(x => x.Report)
                .HasForeignKey(x => x.ReportId)
                .HasPrincipalKey(x => x.Id)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RuleResultEntity>(entity =>
        {
            entity.ToTable("RuleResults");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.RuleId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.RuleName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Severity).HasConversion<string>().HasMaxLength(50);
            entity.Property(x => x.Target).HasMaxLength(500);
            entity.Property(x => x.Message).HasMaxLength(2000);
            entity.Property(x => x.Domain).HasMaxLength(100);
            entity.Property(x => x.AnalyzerVersion).HasMaxLength(100);
            entity.Property(x => x.Project).HasMaxLength(250);
            entity.Property(x => x.ImpactScore).HasPrecision(5, 2);
            entity.Property(x => x.WeightedImpact).HasPrecision(5, 2);
            entity.HasOne(x => x.Report)
                .WithMany(x => x.RuleResults)
                .HasForeignKey(x => x.ReportId)
                .HasPrincipalKey(x => x.Id)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RepositoryEntity>(entity =>
        {
            entity.ToTable("Repositories");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdentityKey).HasMaxLength(64).IsRequired();
            entity.Property(x => x.IdentityPath).HasColumnType("text").IsRequired();
            entity.Property(x => x.WorkingTreePath).HasColumnType("text");
            entity.Property(x => x.GitDirectoryPath).HasColumnType("text").IsRequired();
            entity.Property(x => x.CommonGitDirectoryPath).HasColumnType("text").IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(x => x.FirstDiscoveredAt).HasColumnType("timestamp with time zone");
            entity.Property(x => x.LastDiscoveredAt).HasColumnType("timestamp with time zone");
            entity.HasIndex(x => x.IdentityKey).IsUnique();
            entity.HasIndex(x => new { x.Status, x.LastDiscoveredAt });
        });
    }

    public static async Task EnsureDatabaseAsync(
        AegisDbContext db,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var databaseName = db.Database.GetDbConnection().Database;
        db._logger.LogInformation("Ensuring Aegis database {DatabaseName}", databaseName);
        await db.Database.MigrateAsync(token);
    }
}
