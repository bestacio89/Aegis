using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Owns hierarchical, read-only system exploration over the shared landscape projection.
/// Nodify is used only by the view; this view model contains no Nodify types.
/// </summary>
public sealed partial class SystemTopologyViewModel : ObservableObject
{
    private readonly ArchitectureExplorerProjectionBuilder _projectionBuilder;
    private readonly ArchitectureExplorerLayout _layout;
    private ArchitectureExplorerNodeViewModel _root;
    private ArchitectureExplorerNodeViewModel _current;

    public SystemTopologyViewModel(
        SystemLandscapeViewModel landscape,
        ArchitectureExplorerProjectionBuilder? projectionBuilder = null,
        ArchitectureExplorerLayout? layout = null)
    {
        Landscape = landscape ?? throw new ArgumentNullException(nameof(landscape));
        _projectionBuilder = projectionBuilder ?? new ArchitectureExplorerProjectionBuilder();
        _layout = layout ?? new ArchitectureExplorerLayout();

        _root = _projectionBuilder.Build(Landscape);
        _current = _root;
        Breadcrumbs.Add(_root);
        RefreshVisibleNodes();

        Landscape.PropertyChanged += HandleLandscapePropertyChanged;
    }

    public SystemLandscapeViewModel Landscape { get; }

    public ObservableCollection<ArchitectureExplorerNodeViewModel> VisibleNodes { get; } = [];

    public ObservableCollection<ArchitectureExplorerNodeViewModel> Breadcrumbs { get; } = [];

    public ArchitectureExplorerNodeViewModel CurrentNode => _current;

    public string CurrentScopeName => _current.Name;

    public string CurrentScopeDetail => _current.Detail;

    public bool HasVisibleNodes => VisibleNodes.Count > 0;

    public Visibility EmptyStateVisibility =>
        HasVisibleNodes ? Visibility.Collapsed : Visibility.Visible;

    public bool CanNavigateBack => Breadcrumbs.Count > 1;

    public int VisibleNodeCount => VisibleNodes.Count;

    [ObservableProperty]
    private ArchitectureExplorerNodeViewModel? selectedNode;

    partial void OnSelectedNodeChanged(ArchitectureExplorerNodeViewModel? value)
    {
        OnPropertyChanged(nameof(SelectionStatus));
    }

    public string SelectionStatus => SelectedNode is null
        ? "Select an element to inspect its identity and classification evidence."
        : $"Selected {SelectedNode.Category}: {SelectedNode.Name}.";

    [RelayCommand]
    private void SelectNode(ArchitectureExplorerNodeViewModel? node)
    {
        if (node is null || !VisibleNodes.Any(candidate => candidate.Id == node.Id))
            return;

        SelectedNode = node;
    }

    [RelayCommand]
    private void NavigateInto(ArchitectureExplorerNodeViewModel? node)
    {
        if (node is null || !node.HasChildren
            || !VisibleNodes.Any(candidate => candidate.Id == node.Id))
        {
            return;
        }

        _current = node;
        Breadcrumbs.Add(node);
        SelectedNode = null;
        RefreshVisibleNodes();
    }

    [RelayCommand]
    private void NavigateToBreadcrumb(ArchitectureExplorerNodeViewModel? node)
    {
        if (node is null)
            return;

        var index = -1;
        for (var currentIndex = 0; currentIndex < Breadcrumbs.Count; currentIndex++)
        {
            if (string.Equals(Breadcrumbs[currentIndex].Id, node.Id, StringComparison.Ordinal))
            {
                index = currentIndex;
                break;
            }
        }

        if (index < 0)
            return;

        while (Breadcrumbs.Count > index + 1)
            Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);

        _current = Breadcrumbs[index];
        SelectedNode = null;
        RefreshVisibleNodes();
    }

    [RelayCommand]
    private void NavigateBack()
    {
        if (Breadcrumbs.Count <= 1)
            return;

        Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);
        _current = Breadcrumbs[^1];
        SelectedNode = null;
        RefreshVisibleNodes();
    }

    private void HandleLandscapePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemLandscapeViewModel.TopologyCanvasSize))
            RefreshProjection();
    }

    private void RefreshProjection()
    {
        _root = _projectionBuilder.Build(Landscape);
        _current = _root;
        Breadcrumbs.Clear();
        Breadcrumbs.Add(_root);
        SelectedNode = null;
        RefreshVisibleNodes();
    }

    private void RefreshVisibleNodes()
    {
        VisibleNodes.Clear();

        foreach (var node in _layout.Arrange(_current.Children))
            VisibleNodes.Add(node);

        OnPropertyChanged(nameof(CurrentNode));
        OnPropertyChanged(nameof(CurrentScopeName));
        OnPropertyChanged(nameof(CurrentScopeDetail));
        OnPropertyChanged(nameof(HasVisibleNodes));
        OnPropertyChanged(nameof(EmptyStateVisibility));
        OnPropertyChanged(nameof(CanNavigateBack));
        OnPropertyChanged(nameof(VisibleNodeCount));
    }
}
