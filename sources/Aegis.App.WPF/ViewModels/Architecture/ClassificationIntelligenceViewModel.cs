using System.Collections.ObjectModel;
using Aegis.Shared.Architecture.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Displays one bounded classification-intelligence perspective.
/// </summary>
public sealed partial class ClassificationIntelligenceViewModel : ObservableObject
{
    private readonly ClassificationIntelligenceProjectionBuilder _builder;
    private readonly bool _businessView;

    public ClassificationIntelligenceViewModel(
        ClassificationIntelligenceProjectionBuilder builder,
        bool businessView)
    {
        _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        _businessView = businessView;
        Title = businessView ? "Business View" : "Services View";
        Description = businessView
            ? "Business capabilities and application structure"
            : "Technical services and infrastructure responsibilities";
    }

    [ObservableProperty] private string title = string.Empty;
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private string projectName = "No assessment loaded";
    [ObservableProperty] private bool hasEvidenceRegistry;
    [ObservableProperty] private ClassificationIntelligenceComponentProjection? selectedComponent;
    [ObservableProperty] private ClassificationIntelligenceMembershipProjection? selectedMembership;
    [ObservableProperty] private ClassificationIntelligenceEvidenceProjection? selectedEvidence;

    public ObservableCollection<ClassificationIntelligenceGroupProjection> Groups { get; } = [];
    public ObservableCollection<ClassificationIntelligenceEvidenceProjection> UnassignedEvidence { get; } = [];
    public ObservableCollection<string> Diagnostics { get; } = [];

    public string EvidenceAvailability => HasEvidenceRegistry
        ? "Occurrence-level classification evidence is available. Linkage to a membership is shown separately from observation."
        : "The classification evidence registry is unavailable for this snapshot. No absence-of-evidence conclusion can be drawn.";

    public string SelectedComponentStatus => SelectedComponent is null
        ? "Select a logical component to inspect its memberships and semantic observations."
        : $"{SelectedComponent.Memberships.Count:N0} membership records · {SelectedComponent.Evidence.Count:N0} observed declarations";

    public string SelectedConfidenceSummary => SelectedComponent is null
        ? "No component selected."
        : SelectedComponent.Confidence.ClassifiedMembershipCount == 0
            ? "No valid classified membership confidence values."
            : $"Confidence range {SelectedComponent.Confidence.MinimumConfidence:P1}–{SelectedComponent.Confidence.MaximumConfidence:P1}; mean {SelectedComponent.Confidence.MeanConfidence:P1} (descriptive, not probability).";

    [RelayCommand]
    private void SelectComponent(ClassificationIntelligenceComponentProjection? component)
    {
        if (component is not null)
            SelectedComponent = component;
    }

    public void Update(ProjectArchitectureContext? context)
    {
        SelectedComponent = null;
        SelectedMembership = null;
        SelectedEvidence = null;

        var projection = _businessView
            ? _builder.BuildBusiness(context)
            : _builder.BuildServices(context);

        Title = projection.Title;
        Description = projection.Description;
        ProjectName = string.IsNullOrWhiteSpace(projection.ProjectName)
            ? "No assessment loaded"
            : projection.ProjectName;
        HasEvidenceRegistry = projection.HasEvidenceRegistry;

        Groups.Clear();
        foreach (var group in projection.Groups)
            Groups.Add(group);

        UnassignedEvidence.Clear();
        foreach (var evidence in projection.UnassignedEvidence)
            UnassignedEvidence.Add(evidence);

        Diagnostics.Clear();
        foreach (var diagnostic in projection.Diagnostics)
            Diagnostics.Add(diagnostic);

        OnPropertyChanged(nameof(EvidenceAvailability));
    }

    partial void OnSelectedComponentChanged(ClassificationIntelligenceComponentProjection? value)
    {
        SelectedMembership = value?.Memberships.FirstOrDefault();
        SelectedEvidence = value?.Evidence.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedComponentStatus));
        OnPropertyChanged(nameof(SelectedConfidenceSummary));
    }

    partial void OnSelectedMembershipChanged(ClassificationIntelligenceMembershipProjection? value)
    {
        if (value is null || SelectedComponent is null)
            return;

        SelectedEvidence = SelectedComponent.Evidence.FirstOrDefault(evidence =>
            string.Equals(evidence.CodeComponentId, value.CodeComponentId, StringComparison.Ordinal));
    }
}
