using Aegis.Shared.Architecture.Models;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Creates deterministic, presentation-only projections over an existing
/// classification snapshot. It never creates or changes classification decisions.
/// </summary>
public sealed class ClassificationIntelligenceProjectionBuilder
{
    private static readonly (string Name, string Role)[] BusinessRoles =
    [
        ("Domain", "Domain"),
        ("Business", "Business"),
        ("Application", "Application")
    ];

    private static readonly (string Name, string Role)[] ServicesRoles =
    [
        ("Services", "Services"),
        ("Infrastructure", "Infrastructure")
    ];

    public ClassificationIntelligenceProjection BuildBusiness(ProjectArchitectureContext? context) =>
        Build(context, "Business View", "Business capabilities and application structure", BusinessRoles);

    public ClassificationIntelligenceProjection BuildServices(ProjectArchitectureContext? context) =>
        Build(context, "Services View", "Technical services and infrastructure responsibilities", ServicesRoles);

    private static ClassificationIntelligenceProjection Build(
        ProjectArchitectureContext? context,
        string title,
        string description,
        IReadOnlyList<(string Name, string Role)> roles)
    {
        if (context is null)
            return new ClassificationIntelligenceProjection(title, description, "No assessment loaded", false, [], [], []);

        var components = context.ArchitecturalComponents
            .Where(component => !string.IsNullOrWhiteSpace(component.Id))
            .GroupBy(component => component.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

        var membershipGroups = context.ArchitecturalComponentMemberships
            .Where(membership => !string.IsNullOrWhiteSpace(membership.ArchitecturalComponentId))
            .GroupBy(membership => membership.ArchitecturalComponentId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

        var codeMembershipGroups = context.ArchitecturalComponentMemberships
            .Where(membership => !string.IsNullOrWhiteSpace(membership.CodeComponentId))
            .GroupBy(membership => membership.CodeComponentId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

        var diagnostics = context.ArchitectureClassificationDiagnostics
            .Select(diagnostic => $"{diagnostic.Severity} · {diagnostic.Code}: {diagnostic.Message}"
                + (diagnostic.AffectsCoverage ? " [coverage-affecting]" : string.Empty))
            .OrderBy(message => message, StringComparer.Ordinal)
            .ToList();

        foreach (var duplicate in components.Where(pair => pair.Value.Length > 1))
            diagnostics.Add($"Ambiguous logical component identity '{duplicate.Key}' is excluded from role projection.");

        foreach (var membership in context.ArchitecturalComponentMemberships)
        {
            if (string.IsNullOrWhiteSpace(membership.ArchitecturalComponentId)
                || !components.TryGetValue(membership.ArchitecturalComponentId, out var owner)
                || owner.Length != 1)
            {
                diagnostics.Add($"Membership for code container '{membership.CodeComponentId}' has no unique logical component owner.");
            }

            if (string.IsNullOrWhiteSpace(membership.CodeComponentId))
                diagnostics.Add("A membership record has no code-container identity.");
            else if (codeMembershipGroups.GetValueOrDefault(membership.CodeComponentId)?.Length > 1)
                diagnostics.Add($"Code container '{membership.CodeComponentId}' has multiple membership records; no unique decision is selected.");
        }

        var groups = new List<ClassificationIntelligenceGroupProjection>(roles.Count);
        foreach (var role in roles)
        {
            var roleComponents = context.ArchitecturalComponents
                .Where(component => !string.IsNullOrWhiteSpace(component.Id)
                    && string.Equals(component.Role, role.Role, StringComparison.OrdinalIgnoreCase))
                .GroupBy(component => component.Id, StringComparer.Ordinal)
                .Where(group => group.Count() == 1)
                .Select(group => group.Single())
                .OrderBy(component => component.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(component => component.Id, StringComparer.Ordinal)
                .Select(component =>
                {
                    var memberships = membershipGroups.GetValueOrDefault(component.Id) ?? [];
                    var membershipProjections = memberships
                        .OrderBy(membership => membership.CodeComponentId, StringComparer.Ordinal)
                        .ThenBy(membership => membership.ClassificationSource)
                        .ThenBy(membership => membership.ClassificationRuleId, StringComparer.Ordinal)
                        .ThenBy(membership => membership.Confidence)
                        .ThenBy(membership => membership.MatchedIdentity, StringComparer.Ordinal)
                        .ThenBy(membership => membership.Explanation, StringComparer.Ordinal)
                        .ThenBy(membership => string.Join("|", membership.EvidenceIds.OrderBy(id => id, StringComparer.Ordinal)), StringComparer.Ordinal)
                        .Select(membership => new ClassificationIntelligenceMembershipProjection(
                            membership.CodeComponentId,
                            membership.ClassificationSource.ToString(),
                            membership.Confidence,
                            membership.Explanation,
                            membership.ClassificationRuleId,
                            membership.MatchedIdentity,
                            Array.AsReadOnly(membership.EvidenceIds.OrderBy(id => id, StringComparer.Ordinal).ToArray()),
                            codeMembershipGroups.GetValueOrDefault(membership.CodeComponentId)?.Length ?? 0))
                        .ToArray();

                    var evidenceRegistry = context.ClassificationEvidenceRegistry;
                    var observedEvidence = evidenceRegistry is null
                        ? Array.Empty<ClassificationIntelligenceEvidenceProjection>()
                        : memberships
                            .Where(membership =>
                                !string.IsNullOrWhiteSpace(membership.CodeComponentId)
                                && codeMembershipGroups.TryGetValue(membership.CodeComponentId, out var codeMemberships)
                                && codeMemberships.Length == 1
                                && string.Equals(membership.ArchitecturalComponentId, component.Id, StringComparison.Ordinal))
                            .SelectMany(membership => evidenceRegistry.ForCodeComponent(membership.CodeComponentId))
                            .DistinctBy(evidence => evidence.EvidenceId, StringComparer.Ordinal)
                            .OrderBy(evidence => evidence.RunIndex)
                            .ThenBy(evidence => evidence.SymbolIndex)
                            .Select(evidence => MapEvidence(
                                evidence,
                                memberships.Any(membership => membership.CodeComponentId == evidence.CodeComponentId
                                    && membership.EvidenceIds.Contains(evidence.EvidenceId, StringComparer.Ordinal))))
                            .ToArray();

                    return new ClassificationIntelligenceComponentProjection(
                        component.Id,
                        component.Name,
                        component.ParentId,
                        component.Role ?? string.Empty,
                        component.Description ?? string.Empty,
                        component.CodeContainerCount,
                        component.ProductionSymbolCount,
                        component.TestSymbolCount,
                        component.ClassificationConfidence,
                        Array.AsReadOnly(membershipProjections),
                        Array.AsReadOnly(observedEvidence));
                })
                .ToArray();

            groups.Add(new ClassificationIntelligenceGroupProjection(role.Name, role.Role, Array.AsReadOnly(roleComponents)));
        }

        var registry = context.ClassificationEvidenceRegistry;
        var unassignedEvidence = registry is null
            ? Array.Empty<ClassificationIntelligenceEvidenceProjection>()
            : registry.Evidence
                .Where(evidence =>
                {
                    if (string.IsNullOrWhiteSpace(evidence.CodeComponentId)
                        || !codeMembershipGroups.TryGetValue(evidence.CodeComponentId, out var memberships)
                        || memberships.Length != 1)
                        return true;

                    var membership = memberships[0];
                    return string.IsNullOrWhiteSpace(membership.ArchitecturalComponentId)
                        || !components.TryGetValue(membership.ArchitecturalComponentId, out var owners)
                        || owners.Length != 1;
                })
                .OrderBy(evidence => evidence.RunIndex)
                .ThenBy(evidence => evidence.SymbolIndex)
                .Select(evidence => MapEvidence(evidence, linkedToMembership: false))
                .ToArray();

        return new ClassificationIntelligenceProjection(
            title,
            description,
            context.ProjectName,
            registry is not null,
            Array.AsReadOnly(groups.ToArray()),
            Array.AsReadOnly(unassignedEvidence),
            Array.AsReadOnly(diagnostics.Distinct(StringComparer.Ordinal).OrderBy(message => message, StringComparer.Ordinal).ToArray()));
    }

    private static ClassificationIntelligenceEvidenceProjection MapEvidence(
        ArchitecturalClassificationEvidence evidence,
        bool linkedToMembership) =>
        new(
            evidence.EvidenceId,
            evidence.CodeComponentId,
            evidence.RunIndex,
            evidence.SymbolIndex,
            evidence.RunStatus.ToString(),
            evidence.ResolutionStatus.ToString(),
            evidence.Occurrence.Language,
            evidence.Occurrence.Symbol.Name,
            evidence.Occurrence.Symbol.QualifiedName,
            evidence.Occurrence.Symbol.Kind.ToString(),
            evidence.Occurrence.Symbol.Origin.ToString(),
            evidence.Occurrence.Symbol.FilePath,
            evidence.Occurrence.Symbol.StartLine,
            linkedToMembership);
}

public sealed record ClassificationIntelligenceProjection(
    string Title,
    string Description,
    string ProjectName,
    bool HasEvidenceRegistry,
    IReadOnlyList<ClassificationIntelligenceGroupProjection> Groups,
    IReadOnlyList<ClassificationIntelligenceEvidenceProjection> UnassignedEvidence,
    IReadOnlyList<string> Diagnostics);

public sealed record ClassificationIntelligenceGroupProjection(
    string Name,
    string CanonicalRole,
    IReadOnlyList<ClassificationIntelligenceComponentProjection> Components);

public sealed record ClassificationIntelligenceComponentProjection(
    string Id,
    string Name,
    string? ParentId,
    string Role,
    string Description,
    int CodeContainerCount,
    int ProductionSymbolCount,
    int TestSymbolCount,
    ArchitecturalComponentConfidenceSummary Confidence,
    IReadOnlyList<ClassificationIntelligenceMembershipProjection> Memberships,
    IReadOnlyList<ClassificationIntelligenceEvidenceProjection> Evidence);

public sealed record ClassificationIntelligenceMembershipProjection(
    string CodeComponentId,
    string Source,
    double Confidence,
    string Explanation,
    string? RuleId,
    string? MatchedIdentity,
    IReadOnlyList<string> EvidenceIds,
    int MembershipRecordCount);

public sealed record ClassificationIntelligenceEvidenceProjection(
    string EvidenceId,
    string? CodeComponentId,
    int RunIndex,
    int SymbolIndex,
    string RunStatus,
    string ResolutionStatus,
    string Language,
    string SymbolName,
    string QualifiedName,
    string SymbolKind,
    string Origin,
    string? FilePath,
    int? StartLine,
    bool LinkedToMembership);
