using Aegis.Infrastructure.Data;
using Franz.Common.DependencyInjection;
using Franz.Common.Business.Domain;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Enums;

namespace Aegis.Infrastructure.Persistence;

public interface IReportRepository : IScopedDependency
{
    Task<ReportEntity?> GetFullReportAsync(int id, CancellationToken token = default);
    Task<ReportEntity?> GetLatestAsync(CancellationToken token = default);
    Task<ReportEntity?> GetPreviousForProjectAsync(string projectPath, DateTime currentScanDate, int currentReportId, CancellationToken token = default);
    Task<List<ReportEntity>> GetAllReportsAsync(int? limit = null, CancellationToken token = default);

    // Session lifecycle
    Task<ReportEntity> CreateSessionAsync(string projectPath, ProjectArchitectureContext context, CancellationToken token = default);
    Task CompleteSessionAsync(int reportId, AegisArchitectureReport report, IReadOnlyCollection<RuleResultEntity> results, CancellationToken token = default);
    Task MarkCancelledAsync(int reportId, CancellationToken token = default);
    Task MarkFailedAsync(int reportId, string failureMessage, CancellationToken token = default);

}
