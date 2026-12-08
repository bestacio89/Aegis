using System.Windows;

namespace Aegis.Wpf.ViewModels.Architecture;

public sealed record ArchitectureGraphLayerHeaderViewModel(
    string Name,
    double Left)
{
    /// <summary>
    /// Graph-space decorator position, kept in the same Nodify viewport as nodes and connections.
    /// </summary>
    public Point Location => new(Left, 0);
}
