using Aegis.Infrastructure.Data;
using Aegis.Infrastructure.Persistence;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Enums;
using Franz.Common.EntityFramework.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aegis.Infrastructure.Repositories;

public sealed class ReportRepository : IReportRepository
{
    private readonly AegisDbContext _db;
    private readonly ILogger<ReportRepository> _logger;

    public ReportRepository(AegisDbContext db, ILogger<ReportRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<ReportEntity?> GetFullReportAsync(int id, CancellationToken token = default)
        => await _db.Reports.Include(r => r.RuleResults).AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, token);

    public async Task<ReportEntity?> GetLatestAsync(CancellationToken token = default)
        => await _db.Reports.Include(r => r.RuleResults).OrderByDescending(r => r.ScanDate).FirstOrDefaultAsync(token);

    public async Task<ReportEntity?> GetPreviousForProjectAsync(
        string projectPath,
        DateTime currentScanDate,
        int currentReportId,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var projectPathIdentity = NormalizeProjectPath(projectPath);

        return await _db.Reports
            .AsNoTracking()
            .Include(report => report.RuleResults)
            .Where(report =>
                report.ProjectPath == projectPathIdentity
                && report.Status == AnalysisSessionStatus.Completed
                && (report.ScanDate < currentScanDate
                    || (report.ScanDate == currentScanDate && report.Id < currentReportId)))
            .OrderByDescending(report => report.ScanDate)
            .FirstOrDefaultAsync(token);
    }

    public async Task<List<ReportEntity>> GetAllReportsAsync(int? limit = null, CancellationToken token = default)
    {
        var query = _db.Reports.AsNoTracking().OrderByDescending(r => r.ScanDate);
        if (limit.HasValue)
            query = (IOrderedQueryable<ReportEntity>)query.Take(limit.Value);
        return await query.ToListAsync(token);
    }

    public async Task<ReportEntity> CreateSessionAsync(string projectPath, ProjectArchitectureContext context, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var fullProjectPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectPath));
        var projectPathIdentity = NormalizeProjectPath(fullProjectPath);
        var entity = new ReportEntity
        {
            ScanId = Guid.NewGuid(),
            Status = AnalysisSessionStatus.Running,
            ProjectName = Path.GetFileName(fullProjectPath),
            ProjectPath = projectPathIdentity,
            Language = context.Language,
            Framework = context.DetectedFrameworks.FirstOrDefault() ?? context.Framework ?? "Unknown",



            ScanDate = DateTime.UtcNow,
            RuleResults = new List<RuleResultEntity>()
        };

        _db.Reports.Add(entity);
        await _db.SaveChangesAsync(token);
        _logger.LogInformation("🆕 Created new audit session ID {Id} for {Project}", entity.Id, entity.ProjectName);
        return entity;
    }

    private static string NormalizeProjectPath(string projectPath)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectPath));
        return OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
    }

    public async Task CompleteSessionAsync(
        int reportId,
        AegisArchitectureReport report,
        IReadOnlyCollection<RuleResultEntity> results,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(results);

        var entity = await _db.Reports.FindAsync(new object[] { reportId }, token)
            ?? throw new KeyNotFoundException($"Analysis session {reportId} was not found.");

        if (!AnalysisSessionStatusRules.CanTransition(entity.Status, AnalysisSessionStatus.Completed))
        {
            throw new InvalidOperationException(
                $"Analysis session {reportId} cannot transition from {entity.Status} to {AnalysisSessionStatus.Completed}.");
        }

        entity.TotalViolations = report.TotalViolations;
        entity.HealthIndex = report.Metrics.ProjectHealthIndex;
        entity.WeightedCompliance = report.Metrics.WeightedCompliance;
        entity.FileCount = report.TotalFilesScanned;
        entity.DomainCount = report.Domains.Count;
        entity.ReportJson = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
        entity.Status = AnalysisSessionStatus.Completed;
        entity.CompletedAt = DateTime.UtcNow;
        entity.FailureMessage = null;

        foreach (var result in results)
        {
            result.ReportId = entity.Id;
            result.ScanId = entity.ScanId;
        }

        _db.RuleResults.AddRange(results);
        await _db.SaveChangesAsync(token);

        _logger.LogInformation(
            "Finalized analysis session {Id} for {Project}; {ResultCount} rule results and {Bytes} report bytes committed.",
            entity.Id, entity.ProjectName, results.Count, entity.ReportJson.Length);
    }

    public Task MarkCancelledAsync(int reportId, CancellationToken token = default) =>
        TransitionToTerminalAsync(reportId, AnalysisSessionStatus.Cancelled, null, token);

    public Task MarkFailedAsync(int reportId, string failureMessage, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureMessage);
        return TransitionToTerminalAsync(
            reportId,
            AnalysisSessionStatus.Failed,
            failureMessage.Length <= 4000 ? failureMessage : failureMessage[..4000],
            token);
    }

    private async Task TransitionToTerminalAsync(
        int reportId,
        AnalysisSessionStatus targetStatus,
        string? failureMessage,
        CancellationToken token)
    {
        if (!AnalysisSessionStatusRules.CanTransition(AnalysisSessionStatus.Running, targetStatus))
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "The target status is not a valid terminal state.");
        }

        var updated = await _db.Reports
            .Where(report => report.Id == reportId && report.Status == AnalysisSessionStatus.Running)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(report => report.Status, targetStatus)
                    .SetProperty(report => report.FailureMessage, failureMessage),
                token);

        if (updated == 1)
        {
            _logger.LogInformation("Analysis session {Id} transitioned to {Status}.", reportId, targetStatus);
            return;
        }

        var currentStatus = await _db.Reports
            .AsNoTracking()
            .Where(report => report.Id == reportId)
            .Select(report => (AnalysisSessionStatus?)report.Status)
            .SingleOrDefaultAsync(token);

        if (currentStatus == targetStatus)
            return;
        if (currentStatus is null)
            throw new KeyNotFoundException($"Analysis session {reportId} was not found.");

        throw new InvalidOperationException(
            $"Analysis session {reportId} cannot transition from {currentStatus} to {targetStatus}.");
    }
}