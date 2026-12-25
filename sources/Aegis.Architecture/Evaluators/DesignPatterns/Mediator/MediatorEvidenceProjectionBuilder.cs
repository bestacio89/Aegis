using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Projects M4's resolved mediator call observations onto source files.
/// It does not interpret runtime dispatch, handler resolution, or execution.
/// </summary>
public static class MediatorEvidenceProjectionBuilder
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public static MediatorEvidenceProjection Build(
        ProjectArchitectureContext context,
        MediatorContractIndex index)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(index);

        var locatedCalls = new List<LocatedCall>();
        var unattributedEvidenceCount = 0;

        foreach (var call in index.DispatchCalls)
        {
            if (TryCreateLocatedCall(
                    call.Evidence,
                    call.CallerMethod,
                    call.TargetMethod,
                    call.Definition.FullyQualifiedName,
                    MediatorCallKind.Dispatch,
                    out var locatedCall))
            {
                locatedCalls.Add(locatedCall);
            }
            else
            {
                unattributedEvidenceCount++;
            }
        }

        foreach (var call in index.DirectHandlerCalls)
        {
            if (TryCreateLocatedCall(
                    call.Evidence,
                    call.CallerMethod,
                    call.TargetMethod,
                    call.Definition.FullyQualifiedName,
                    MediatorCallKind.DirectHandler,
                    out var locatedCall))
            {
                locatedCalls.Add(locatedCall);
            }
            else
            {
                unattributedEvidenceCount++;
            }
        }

        var fileProjections = new List<MediatorFileEvidenceProjection>();
        var ambiguousFileCount = 0;
        var duplicateObservationsCollapsed = 0;

        foreach (var fileGroup in locatedCalls
                     .GroupBy(call => call.FilePath, PathComparer)
                     .OrderBy(group => group.Key, PathComparer))
        {
            var dispatch = ResolveMeasurements(
                fileGroup.Where(call => call.Kind == MediatorCallKind.Dispatch));
            var directHandler = ResolveMeasurements(
                fileGroup.Where(call => call.Kind == MediatorCallKind.DirectHandler));

            var fileIsAmbiguous = dispatch.IsAmbiguous || directHandler.IsAmbiguous;
            if (fileIsAmbiguous)
                ambiguousFileCount++;

            duplicateObservationsCollapsed +=
                dispatch.DuplicateObservationsCollapsed
                + directHandler.DuplicateObservationsCollapsed;

            fileProjections.Add(new MediatorFileEvidenceProjection(
                fileGroup.Key,
                ResolveOwnership(context, fileGroup.Key),
                dispatch.IsAmbiguous ? null : dispatch.Count,
                directHandler.IsAmbiguous ? null : directHandler.Count,
                dispatch.EvidenceIds,
                directHandler.EvidenceIds,
                Array.AsReadOnly(fileGroup
                    .Where(call => call.LineNumber.HasValue)
                    .Select(call => call.LineNumber!.Value)
                    .Distinct()
                    .Order()
                    .ToArray()),
                dispatch.DuplicateObservationsCollapsed
                    + directHandler.DuplicateObservationsCollapsed,
                dispatch.IsAmbiguous,
                directHandler.IsAmbiguous));
        }

        var hasCallEvidence = index.DispatchCalls.Count > 0
            || index.DirectHandlerCalls.Count > 0;

        var status = index.Status switch
        {
            MediatorContractIndexStatus.Incomplete => MediatorEvidenceProjectionStatus.Incomplete,
            MediatorContractIndexStatus.NotApplicable when !hasCallEvidence =>
                MediatorEvidenceProjectionStatus.NotApplicable,
            _ when ambiguousFileCount > 0 => MediatorEvidenceProjectionStatus.Ambiguous,
            _ when unattributedEvidenceCount > 0 => MediatorEvidenceProjectionStatus.Incomplete,
            _ when !hasCallEvidence => MediatorEvidenceProjectionStatus.NoCallEvidence,
            _ => MediatorEvidenceProjectionStatus.Complete
        };

        return new MediatorEvidenceProjection(
            index.Status,
            status,
            Array.AsReadOnly(fileProjections.ToArray()),
            unattributedEvidenceCount,
            ambiguousFileCount,
            duplicateObservationsCollapsed);
    }

    private static bool TryCreateLocatedCall(
        SemanticRelationshipEvidence evidence,
        SemanticSymbol caller,
        SemanticSymbol target,
        string contractIdentity,
        MediatorCallKind kind,
        out LocatedCall locatedCall)
    {
        locatedCall = null!;

        var locations = new HashSet<SourceLocation>();
        foreach (var provenance in evidence.Relationship.Provenance ?? [])
        {
            if (!TryNormalizeFilePath(provenance.FilePath, out var filePath))
                continue;

            var line = provenance.StartLine is > 0
                ? provenance.StartLine
                : null;
            var column = line.HasValue && provenance.StartColumn is > 0
                ? provenance.StartColumn
                : null;

            locations.Add(new SourceLocation(filePath, line, column));
        }

        if (locations.Count != 1)
            return false;

        var location = locations.Single();
        locatedCall = new LocatedCall(
            location.FilePath,
            location.LineNumber,
            location.ColumnNumber,
            evidence.RunIndex,
            evidence.EvidenceId,
            caller.Id,
            target.Id,
            contractIdentity,
            kind);

        return true;
    }

    private static MeasurementResolution ResolveMeasurements(
        IEnumerable<LocatedCall> source)
    {
        var calls = source.ToArray();
        if (calls.Length == 0)
        {
            return new MeasurementResolution(
                null,
                Array.Empty<string>(),
                0,
                false);
        }

        var measuredSites = new List<LocatedCall>();
        var evidenceIds = new List<string>();
        var duplicateCount = 0;
        var isAmbiguous = false;

        foreach (var lineGroup in calls
                     .GroupBy(call => call.LineNumber)
                     .OrderBy(group => group.Key))
        {
            if (!lineGroup.Key.HasValue)
            {
                var runGroups = lineGroup.GroupBy(call => call.RunIndex).ToArray();
                if (runGroups.Length > 1)
                {
                    isAmbiguous = true;
                    evidenceIds.AddRange(lineGroup.Select(call => call.EvidenceId));
                    continue;
                }

                measuredSites.AddRange(lineGroup);
                evidenceIds.AddRange(lineGroup.Select(call => call.EvidenceId));
                continue;
            }

            if (lineGroup.Any(call => !call.ColumnNumber.HasValue)
                && lineGroup.Any(call => call.ColumnNumber.HasValue))
            {
                isAmbiguous = true;
                evidenceIds.AddRange(lineGroup.Select(call => call.EvidenceId));
                continue;
            }

            foreach (var columnGroup in lineGroup
                         .GroupBy(call => call.ColumnNumber)
                         .OrderBy(group => group.Key))
            {
                var observations = columnGroup.ToArray();
                if (!columnGroup.Key.HasValue)
                {
                    if (observations.Length > 1)
                    {
                        isAmbiguous = true;
                        evidenceIds.AddRange(observations.Select(call => call.EvidenceId));
                        continue;
                    }

                    measuredSites.Add(observations[0]);
                    evidenceIds.Add(observations[0].EvidenceId);
                    continue;
                }

                var signatures = observations
                    .Select(call => call.Signature)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                if (signatures.Length > 1)
                {
                    isAmbiguous = true;
                    evidenceIds.AddRange(observations.Select(call => call.EvidenceId));
                    continue;
                }

                measuredSites.Add(observations[0]);
                evidenceIds.AddRange(observations.Select(call => call.EvidenceId));
                duplicateCount += observations.Length - 1;
            }
        }

        return new MeasurementResolution(
            isAmbiguous ? null : measuredSites.Count,
            Array.AsReadOnly(evidenceIds
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray()),
            duplicateCount,
            isAmbiguous);
    }

    private static ProjectSourceRootOwnership ResolveOwnership(
        ProjectArchitectureContext context,
        string filePath)
    {
        var matchingModules = context.Modules
            .Where(module => IsWithinPath(filePath, module.Path))
            .OrderByDescending(module => NormalizePath(module.Path).Length)
            .ToArray();

        if (matchingModules.Length == 0)
            return ProjectSourceRootOwnership.Unknown;

        var longestModulePathLength = NormalizePath(matchingModules[0].Path).Length;
        var owningModules = matchingModules
            .Where(module => NormalizePath(module.Path).Length == longestModulePathLength)
            .ToArray();

        if (owningModules.Length != 1)
            return ProjectSourceRootOwnership.Unknown;

        var module = owningModules[0];
        if (module.IsTestProject
            || module.IsTestSupport
            || IsTestKind(module.Type)
            || IsTestKind(module.ProjectKind))
        {
            return ProjectSourceRootOwnership.Test;
        }

        var matchingRoots = module.SourceRoots
            .Where(root =>
                !root.IsGenerated
                && (root.Languages.Count == 0
                    || root.Languages.Contains("C#", StringComparer.OrdinalIgnoreCase))
                && IsWithinPath(filePath, root.Directory))
            .OrderByDescending(root => NormalizePath(root.Directory).Length)
            .ToArray();

        if (matchingRoots.Length == 0)
            return ProjectSourceRootOwnership.Unknown;

        var longestRootPathLength = NormalizePath(matchingRoots[0].Directory).Length;
        var owningRoots = matchingRoots
            .Where(root => NormalizePath(root.Directory).Length == longestRootPathLength)
            .ToArray();

        if (owningRoots.Length != 1)
            return ProjectSourceRootOwnership.Unknown;

        return owningRoots[0].Ownership;
    }

    private static bool IsTestKind(string? value) =>
        string.Equals(value, "Test", StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, "TestSupport", StringComparison.OrdinalIgnoreCase);

    private static bool IsWithinPath(string candidate, string parent)
    {
        if (!TryNormalizeFilePath(candidate, out var normalizedCandidate)
            || !TryNormalizeFilePath(parent, out var normalizedParent))
        {
            return false;
        }

        if (PathComparer.Equals(normalizedCandidate, normalizedParent))
            return true;

        var parentPrefix = normalizedParent.EndsWith(
            Path.DirectorySeparatorChar)
            ? normalizedParent
            : normalizedParent + Path.DirectorySeparatorChar;

        return normalizedCandidate.StartsWith(
            parentPrefix,
            PathComparison);
    }

    private static string NormalizePath(string path) =>
        TryNormalizeFilePath(path, out var normalized)
            ? normalized
            : string.Empty;

    private static bool TryNormalizeFilePath(
        string? path,
        out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return false;

        try
        {
            normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or IOException
                or NotSupportedException)
        {
            return false;
        }
    }

    private enum MediatorCallKind
    {
        Dispatch,
        DirectHandler
    }

    private sealed record SourceLocation(
        string FilePath,
        int? LineNumber,
        int? ColumnNumber);

    private sealed record LocatedCall(
        string FilePath,
        int? LineNumber,
        int? ColumnNumber,
        int RunIndex,
        string EvidenceId,
        string CallerSymbolId,
        string TargetSymbolId,
        string ContractIdentity,
        MediatorCallKind Kind)
    {
        public string Signature => string.Join(
            "|",
            CallerSymbolId,
            TargetSymbolId,
            ContractIdentity,
            Kind);
    }

    private sealed record MeasurementResolution(
        int? Count,
        IReadOnlyList<string> EvidenceIds,
        int DuplicateObservationsCollapsed,
        bool IsAmbiguous);
}
