using System.Windows;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Immutable WPF presentation node for hierarchical architecture exploration.
/// The identity and contributing component IDs are owned by Aegis, not Nodify.
/// </summary>
public sealed record ArchitectureExplorerNodeViewModel(
    string Id,
    string Name,
    string Category,
    string Detail,
    IReadOnlyList<ArchitectureExplorerNodeViewModel> Children,
    IReadOnlyList<string> ContributingElementIds)
{
    public ArchitectureExplorerNodeKind NodeKind { get; init; } = ArchitectureExplorerNodeKind.LogicalComponent;

    public Point Location { get; init; }

    public double CardWidth { get; init; } = 292;

    public bool HasChildren => Children.Count > 0;

    public string ChildCountLabel => HasChildren ? $"{Children.Count} ELEMENTS" : string.Empty;

    public string PresentationLabel => NodeKind switch
    {
        ArchitectureExplorerNodeKind.SystemRoot => "SYSTEM ROOT",
        ArchitectureExplorerNodeKind.LogicalComponent => "ARCHITECTURE",
        ArchitectureExplorerNodeKind.CodeContainer => "CODE CONTAINER",
        ArchitectureExplorerNodeKind.Collection => "INVENTORY",
        ArchitectureExplorerNodeKind.UnresolvedResponsibilityGroup => "OWNERSHIP UNRESOLVED",
        ArchitectureExplorerNodeKind.UnresolvedCodeContainer => "RESPONSIBILITY UNRESOLVED",
        ArchitectureExplorerNodeKind.BuildModule => "BUILD ARTIFACT",
        ArchitectureExplorerNodeKind.ExternalResource => "EXTERNAL RESOURCE",
        _ => "ARCHITECTURE ELEMENT"
    };

    public string PresentationGlyph => NodeKind switch
    {
        ArchitectureExplorerNodeKind.SystemRoot => "◈",
        ArchitectureExplorerNodeKind.LogicalComponent => "◇",
        ArchitectureExplorerNodeKind.CodeContainer => "▣",
        ArchitectureExplorerNodeKind.Collection => "▤",
        ArchitectureExplorerNodeKind.UnresolvedResponsibilityGroup => "!",
        ArchitectureExplorerNodeKind.UnresolvedCodeContainer => "!",
        ArchitectureExplorerNodeKind.BuildModule => "▦",
        ArchitectureExplorerNodeKind.ExternalResource => "◎",
        _ => "•"
    };

    public Visibility NavigationVisibility =>
        HasChildren ? Visibility.Visible : Visibility.Collapsed;

    public string AutomationName =>
        $"{Category}: {Name}";

    public string ExploreAutomationName => $"Explore {Name} contents";

    public string AutomationHelpText
    {
        get
        {
            var navigation = HasChildren
                ? $" Contains {Children.Count} directly accessible elements."
                : " No child elements are available.";
            return string.Concat(Detail, $" Identity: {Id}.", navigation);
        }
    }
}
