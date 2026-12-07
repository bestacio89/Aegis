using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Owns topology-only selection state while consuming the shared system architecture projection.
/// Relationship emphasis and evidence inspection remain in the Relationship Ledger.
/// </summary>
public sealed partial class SystemTopologyViewModel : ObservableObject
{
    public SystemTopologyViewModel(SystemLandscapeViewModel landscape)
    {
        Landscape = landscape ?? throw new ArgumentNullException(nameof(landscape));
        Landscape.PropertyChanged += HandleLandscapePropertyChanged;
    }

    public SystemLandscapeViewModel Landscape { get; }

    [ObservableProperty]
    private SystemLandscapeTopologyNodeViewModel? selectedNode;

    partial void OnSelectedNodeChanged(SystemLandscapeTopologyNodeViewModel? value)
    {
        foreach (var node in Landscape.TopologyNodes)
        {
            node.IsSelected = ReferenceEquals(node, value);
            node.IsRelated = false;
            node.IsDimmed = false;
        }
    }

    [RelayCommand]
    private void SelectNode(SystemLandscapeTopologyNodeViewModel? node)
    {
        SelectedNode = ReferenceEquals(SelectedNode, node) ? null : node;
    }

    private void HandleLandscapePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemLandscapeViewModel.TopologyCanvasSize))
            SelectedNode = null;
    }
}
