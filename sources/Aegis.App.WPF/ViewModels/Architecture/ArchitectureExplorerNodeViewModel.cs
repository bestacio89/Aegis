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
    IReadOnlyList<string> LeafComponentIds)
{
    public Point Location { get; init; }

    public bool HasChildren => Children.Count > 0;

    public Visibility NavigationVisibility =>
        HasChildren ? Visibility.Visible : Visibility.Collapsed;

    public string AutomationName =>
        $"{Category}: {Name}";

    public string AutomationHelpText
    {
        get
        {
            var navigation = HasChildren
                ? $" Contains {Children.Count} directly accessible elements."
                : " No child elements are available.";
            return string.Concat(Detail, navigation);
        }
    }
}
