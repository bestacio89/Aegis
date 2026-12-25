using System.Windows;

namespace Aegis.Wpf.ViewModels.Architecture;

public sealed record ArchitectureGraphLayerHeaderViewModel(
    string Name,
    double Left,
    double Top,
    double Width,
    double Height,
    int NodeCount)
{
    /// <summary>
    /// Immutable graph-space position for a compact architecture cluster boundary.
    /// </summary>
    public Point Location => new(Left, Top);

    public string AutomationName => $"{Name} architecture cluster, {NodeCount:N0} nodes";
}
