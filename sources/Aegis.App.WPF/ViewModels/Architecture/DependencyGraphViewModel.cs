using Aegis.Architecture.Analysis.Projection;
using Aegis.Shared.Architecture.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Presents a navigable graph projection of detector-reported dependencies.
/// It does not infer, validate, or mutate architectural relationships.
/// </summary>
public sealed partial class DependencyGraphViewModel : ObservableObject
{
    private const double GraphLeftMargin = 32;
    private const double GraphTopMargin = 88;
    private const double MinimumGraphZoom = 0.05;
    private const double MaximumGraphZoom = 2.0;
    private const double GraphZoomStep = 0.1;
    private const double GraphFitPadding = 48;

    private ProjectArchitectureContext? _context;
    private readonly ArchitectureGraphViewOptions _graphOptions;
    private readonly int _defaultRollupDepth;
    private IReadOnlyList<GraphRelation> _activeRelations = [];
    private IReadOnlyList<GraphNode> _activeNodes = [];
    private bool _refreshingProjection;
    private bool _hasUserSelectedProjection;
    private bool _fitToView = true;
    private double _viewportWidth;
    private double _viewportHeight;

    public DependencyGraphViewModel(ArchitectureGraphViewOptions? graphOptions = null)
    {
        _graphOptions = graphOptions ?? new ArchitectureGraphViewOptions();
        _defaultRollupDepth = _graphOptions.Depth;
        _graphOptions.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ArchitectureGraphViewOptions.Depth))
            {
                OnPropertyChanged(nameof(RollupDepth));
                RefreshProjection();
            }
        };
        LayerFilters = ["All"];
        GraphProjectionOptions = ["Build modules"];
    }

    public int RollupDepth { get => _graphOptions.Depth; set => _graphOptions.Depth = value; }
    public IReadOnlyList<int> DepthOptions { get; } = Enumerable.Range(1, 8).ToArray();
    public string BasePackageLabel { get; private set; } = "Base package: not available";

    public ObservableCollection<ArchitectureDependencyContext> Dependencies { get; private set; } = new();

    public IReadOnlyList<string> GraphProjectionOptions { get; private set; }

    public string GroupingLabel => GraphProjection switch
    {
        "Architectural components" => "ARCHITECTURAL ROLES",
        "Code containers" => "RESPONSIBILITY / CONTAINER KIND",
        _ => "ARCHITECTURE LAYERS"
    };

    public string NodeCountLabel => GraphProjection switch
    {
        "Architectural components" => "ARCHITECTURAL COMPONENTS",
        "Code containers" => "CODE CONTAINERS",
        _ => "BUILD MODULES"
    };

    public string ResponsibilityResolutionSummary { get; private set; } =
        "Responsibility resolution is not available until an assessment is loaded.";

    public string ProjectionDescription => GraphProjection switch
    {
        "Architectural components" =>
            "Logical architecture components and dependencies aggregated through uniquely resolved code-container membership. External resource interactions remain in System Landscape.",
        "Code containers" =>
            "Language-native packages, namespaces, and modules. Shows directed dependencies only between distinct module-level package groups; intra-module relationships and ambiguous ownership remain in the Relationship Ledger. Build references are promoted only when each module maps to exactly one code container.",
        _ =>
            "Build-system modules and project references. This projection describes build boundaries, not logical architecture or code-container dependencies."
    };

    public ObservableCollection<ArchitectureGraphNodeViewModel> GraphNodes { get; } = new();

    public ObservableCollection<ArchitectureGraphEdgeViewModel> GraphEdges { get; } = new();

    public ObservableCollection<ArchitectureGraphLayerHeaderViewModel> GraphLayerHeaders { get; } = new();

    public IReadOnlyList<string> LayerFilters { get; private set; }

    [ObservableProperty] private string projectName = "No assessment loaded";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string graphProjection = "Build modules";
    [ObservableProperty] private string selectedLayer = "All";
    [ObservableProperty] private ArchitectureGraphNodeViewModel? selectedGraphNode;
    [ObservableProperty] private ArchitectureGraphEdgeViewModel? selectedGraphEdge;
    [ObservableProperty] private int totalDependencies;
    [ObservableProperty] private int testRelationshipCount;
    [ObservableProperty] private int filteredDependencies;
    [ObservableProperty] private int visibleNodeCount;
    [ObservableProperty] private int hiddenNodeCount;
    [ObservableProperty] private int hiddenRelationshipCount;
    [ObservableProperty] private int componentCount;
    [ObservableProperty] private int layerCount;
    [ObservableProperty] private double graphWidth = 960;
    [ObservableProperty] private double graphHeight = 520;
    [ObservableProperty] private double graphZoom = 1.0;
    [ObservableProperty] private bool isInspectorVisible;
    [ObservableProperty] private bool isFilterDrawerOpen;

    public double ScaledGraphWidth => Math.Ceiling(GraphWidth * GraphZoom);

    public double ScaledGraphHeight => Math.Ceiling(GraphHeight * GraphZoom);

    public string GraphZoomLabel => $"{GraphZoom:P0}";

    partial void OnGraphZoomChanged(double value)
    {
        OnPropertyChanged(nameof(ScaledGraphWidth));
        OnPropertyChanged(nameof(ScaledGraphHeight));
        OnPropertyChanged(nameof(GraphZoomLabel));
    }

    partial void OnGraphWidthChanged(double value) =>
        OnPropertyChanged(nameof(ScaledGraphWidth));

    partial void OnGraphHeightChanged(double value) =>
        OnPropertyChanged(nameof(ScaledGraphHeight));

    public void UpdateViewportSize(double width, double height)
    {
        if (!double.IsFinite(width)
            || !double.IsFinite(height)
            || width <= 0
            || height <= 0)
        {
            return;
        }

        if (Math.Abs(_viewportWidth - width) < 0.5
            && Math.Abs(_viewportHeight - height) < 0.5)
        {
            return;
        }

        _viewportWidth = width;
        _viewportHeight = height;

        if (_fitToView)
            ApplyFitZoom();
    }

    private void ApplyFitZoom()
    {
        if (_viewportWidth <= 0 || _viewportHeight <= 0)
            return;

        var availableWidth = Math.Max(1, _viewportWidth - GraphFitPadding);
        var availableHeight = Math.Max(1, _viewportHeight - GraphFitPadding);
        var widthScale = availableWidth / Math.Max(1, GraphWidth);
        var heightScale = availableHeight / Math.Max(1, GraphHeight);
        GraphZoom = Math.Clamp(
            Math.Min(widthScale, heightScale),
            MinimumGraphZoom,
            MaximumGraphZoom);
    }

    partial void OnSearchTextChanged(string value) => RefreshFilter();

    partial void OnGraphProjectionChanged(string value)
    {
        SelectedGraphNode = null;
        OnPropertyChanged(nameof(GroupingLabel));
        OnPropertyChanged(nameof(NodeCountLabel));
        OnPropertyChanged(nameof(ProjectionDescription));
        if (!_refreshingProjection)
        {
            _hasUserSelectedProjection = true;
            RefreshProjection();
        }
    }

    partial void OnSelectedLayerChanged(string value) => RefreshFilter();

    partial void OnSelectedGraphNodeChanged(ArchitectureGraphNodeViewModel? value)
    {
        if (value is not null)
            SelectedGraphEdge = null;

        foreach (var node in GraphNodes)
            node.IsSelected = ReferenceEquals(node, value);
    }

    partial void OnSelectedGraphEdgeChanged(ArchitectureGraphEdgeViewModel? value)
    {
        if (value is not null && SelectedGraphNode is not null)
        {
            var selectedEdgeId = value.GraphEdgeId;
            SelectedGraphNode = null;
            RefreshFilter();

            value = GraphEdges.FirstOrDefault(edge =>
                string.Equals(edge.GraphEdgeId, selectedEdgeId, StringComparison.Ordinal));
            SelectedGraphEdge = value;
            return;
        }

        if (value is not null)
            SelectedGraphNode = null;

        foreach (var edge in GraphEdges)
            edge.IsSelected = ReferenceEquals(edge, value);
    }

    public void Update(ProjectArchitectureContext? context)
    {
        _context = context;
        ProjectName = string.IsNullOrWhiteSpace(context?.ProjectName)
            ? "No architecture context available"
            : context.ProjectName;

        var dependencies = Array.Empty<ArchitectureDependencyContext>();

        SelectedGraphNode = null;
        _hasUserSelectedProjection = false;
        Dependencies = new ObservableCollection<ArchitectureDependencyContext>(dependencies);
        OnPropertyChanged(nameof(Dependencies));

        RefreshProjection();
    }

    private void RefreshProjection()
    {
        if (_refreshingProjection) return;
        _refreshingProjection = true;
        try
        {
            var projection = _context?.ArchitectureGraphProjection ?? new ArchitectureGraphProjection([], [], []);
            var rollup = _context is null
                ? ArchitectureGraphRollup.Apply(projection, null, _graphOptions.Depth)
                : ArchitectureGraphRollup.Apply(_context, null, _graphOptions.Depth);
            BasePackageLabel = rollup.BasePackageLabel;
            OnPropertyChanged(nameof(BasePackageLabel));

            var logicalNodes = rollup.Nodes.Where(node => node.Kind == Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.LogicalComponent).ToArray();
            var codeNodes = rollup.Nodes.Where(node => node.Kind == Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.CodeComponent).ToArray();
            var moduleNodes = rollup.Nodes.Where(node => node.Kind == Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.BuildModule).ToArray();
            var productionContainers = _context?.ProductionComponents ?? [];
            var logicalComponentIds = (_context?.ArchitecturalComponents ?? [])
                .Where(component => !string.IsNullOrWhiteSpace(component.Id))
                .Select(component => component.Id)
                .ToHashSet(StringComparer.Ordinal);
            var resolvedMemberships = (_context?.ArchitecturalComponentMemberships ?? [])
                .Where(item => !string.IsNullOrWhiteSpace(item.CodeComponentId))
                .GroupBy(item => item.CodeComponentId, StringComparer.Ordinal)
                .Where(group => group.Count() == 1)
                .Select(group => group.Single())
                .Where(item =>
                    item.ClassificationSource != Aegis.Shared.Architecture.Enums.ArchitectureClassificationSource.Unclassified
                    && !string.IsNullOrWhiteSpace(item.ArchitecturalComponentId)
                    && double.IsFinite(item.Confidence)
                    && item.Confidence is >= 0 and <= 1
                    && logicalComponentIds.Contains(item.ArchitecturalComponentId))
                .Select(item => item.CodeComponentId)
                .ToHashSet(StringComparer.Ordinal);
            var resolvedResponsibilities = productionContainers.Count(item => resolvedMemberships.Contains(item.Id));
            var unresolvedResponsibilities = Math.Max(0, productionContainers.Count - resolvedResponsibilities);
            var diagnostics = _context?.ArchitectureClassificationDiagnostics.Count(item => item.AffectsCoverage) ?? 0;
            ResponsibilityResolutionSummary = $"Responsibility resolution: {resolvedResponsibilities:N0}/{productionContainers.Count:N0} production code containers have resolved architectural responsibilities; {unresolvedResponsibilities:N0} unresolved; {diagnostics:N0} coverage diagnostics.";

            var options = new List<string> { "Build modules" };
            if (codeNodes.Length > 0) options.Add("Code containers");
            if (logicalNodes.Length > 0) options.Add("Architectural components");
            GraphProjectionOptions = options;
            var preferred = codeNodes.Length > 0 ? "Code containers" : logicalNodes.Length > 0 ? "Architectural components" : "Build modules";
            if (!GraphProjectionOptions.Contains(GraphProjection, StringComparer.OrdinalIgnoreCase)
                || (!_hasUserSelectedProjection && !string.Equals(GraphProjection, preferred, StringComparison.OrdinalIgnoreCase)))
                GraphProjection = preferred;

            var selectedNodeKind = GraphProjection switch
            {
                "Architectural components" => Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.LogicalComponent,
                "Code containers" => Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.CodeComponent,
                _ => Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.BuildModule
            };
            var selectedNodes = GraphProjection switch
            {
                "Architectural components" => logicalNodes,
                "Code containers" => codeNodes,
                _ => moduleNodes
            };
            _activeNodes = selectedNodes
                .Select(node => new GraphNode(
                    node.GroupKey,
                    node.Name,
                    node.ArchitecturalRole ?? node.ComponentKind ?? "Unclassified"))
                .ToArray();

            var nodesByGroup = rollup.Nodes.ToDictionary(node => node.GroupKey, StringComparer.Ordinal);
            var codeGroupsByModulePath = codeNodes
                .Where(node => node.LeafComponentIds.Count == 1)
                .Select(node => (Node: node, Path: NormalizeModulePath(node.ModulePath)))
                .Where(item => item.Path is not null)
                .GroupBy(item => item.Path!, ModulePathComparer)
                .Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.Single().Node.GroupKey, ModulePathComparer);
            var codeGroupByBuildModule = moduleNodes
                .Select(node => (Node: node, Path: NormalizeModulePath(node.ModulePath)))
                .Where(item => item.Path is not null && codeGroupsByModulePath.ContainsKey(item.Path))
                .ToDictionary(
                    item => item.Node.GroupKey,
                    item => codeGroupsByModulePath[item.Path!],
                    StringComparer.Ordinal);

            IReadOnlyDictionary<string, string> moduleGroupByCodeGroup =
                string.Equals(GraphProjection, "Code containers", StringComparison.Ordinal)
                    ? ArchitectureRelationshipProjectionPolicy.ResolveCodeContainerModuleGroups(codeNodes, projection)
                    : new Dictionary<string, string>(StringComparer.Ordinal);

            var projectedRelations = rollup.Edges
                .Select(edge =>
                {
                    var source = nodesByGroup[edge.SourceGroupKey];
                    var target = nodesByGroup[edge.TargetGroupKey];
                    if (source.Kind == selectedNodeKind && target.Kind == selectedNodeKind)
                        return (Edge: edge, SourceGroupKey: edge.SourceGroupKey, TargetGroupKey: edge.TargetGroupKey);

                    if (string.Equals(GraphProjection, "Code containers", StringComparison.Ordinal)
                        && source.Kind == Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.BuildModule
                        && target.Kind == Aegis.Shared.Architecture.Enums.ArchitectureGraphNodeKind.BuildModule
                        && codeGroupByBuildModule.TryGetValue(edge.SourceGroupKey, out var codeSource)
                        && codeGroupByBuildModule.TryGetValue(edge.TargetGroupKey, out var codeTarget))
                    {
                        return (Edge: edge, SourceGroupKey: codeSource, TargetGroupKey: codeTarget);
                    }

                    return (Edge: (ArchitectureGraphRollupEdge?)null,
                        SourceGroupKey: string.Empty, TargetGroupKey: string.Empty);
                })
                .Where(item => item.Edge is not null)
                .Where(item =>
                    !string.Equals(item.SourceGroupKey, item.TargetGroupKey, StringComparison.Ordinal))
                .Where(item =>
                    !string.Equals(GraphProjection, "Code containers", StringComparison.Ordinal)
                    || ArchitectureRelationshipProjectionPolicy.IsInterModuleRelationship(
                        item.SourceGroupKey,
                        item.TargetGroupKey,
                        moduleGroupByCodeGroup,
                        codeNodes.Select(node => node.GroupKey).ToHashSet(StringComparer.Ordinal)))
                .OrderBy(item => item.SourceGroupKey, StringComparer.Ordinal)
                .ThenBy(item => item.TargetGroupKey, StringComparer.Ordinal)
                .ThenBy(item => item.Edge!.Domain)
                .ThenBy(item => item.Edge!.Scope, StringComparer.Ordinal)
                .ToArray();

            _activeRelations = projectedRelations.Select(item =>
            {
                var edge = item.Edge!;
                var source = nodesByGroup[item.SourceGroupKey];
                var target = nodesByGroup[item.TargetGroupKey];
                var knownKinds = edge.RelationshipKinds.Where(kind => kind != Aegis.Shared.Architecture.Enums.ArchitectureRelationshipKind.Unknown).Select(kind => kind.ToString()).ToArray();
                var type = knownKinds.Length > 0 ? string.Join(", ", knownKinds) : string.Join(", ", edge.ProviderRelationshipKinds);
                var evidence = string.Join(", ", edge.Evidence.Select(item => $"{item.Domain}[{item.OccurrenceIndex}]"));
                return new GraphRelation(
                    $"{item.SourceGroupKey}->{item.TargetGroupKey}:{edge.Domain}:{edge.Scope}",
                    edge.Domain.ToString(),
                    edge.Scope,
                    item.SourceGroupKey,
                    item.TargetGroupKey,
                    source.Name,
                    target.Name,
                    source.ArchitecturalRole ?? source.ComponentKind ?? source.ResourceKind ?? source.Kind.ToString(),
                    target.ArchitecturalRole ?? target.ComponentKind ?? target.ResourceKind ?? target.Kind.ToString(),
                    string.IsNullOrWhiteSpace(type) ? "Unclassified" : type,
                    evidence,
                    edge.LeafEdgeIds,
                    edge.Evidence,
                    edge.EvidenceFiles,
                    edge.RelationshipCount);
            }).ToArray();

            TestRelationshipCount = _activeRelations
                .Where(edge => string.Equals(edge.Scope, "Test", StringComparison.OrdinalIgnoreCase))
                .Sum(edge => edge.RelationshipCount);
            OnPropertyChanged(nameof(ProjectionDescription));
            OnPropertyChanged(nameof(ResponsibilityResolutionSummary));
            OnPropertyChanged(nameof(NodeCountLabel));
            OnPropertyChanged(nameof(GraphProjectionOptions));
            LayerFilters = ["All", .. _activeRelations.SelectMany(item => new[] { item.SourceLayer, item.TargetLayer })
                .Concat(_activeNodes.Select(item => item.Group)).Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase)];
            if (!LayerFilters.Contains(SelectedLayer, StringComparer.OrdinalIgnoreCase)) SelectedLayer = "All";
            OnPropertyChanged(nameof(LayerFilters));
            OnPropertyChanged(nameof(GroupingLabel));
            TotalDependencies = _activeRelations.Sum(item => item.RelationshipCount);
            ComponentCount = _activeNodes.Count > 0 ? _activeNodes.Count : _activeRelations.SelectMany(item => new[] { item.SourceId, item.TargetId }).Distinct(StringComparer.Ordinal).Count();
            LayerCount = _activeNodes.Count > 0 ? _activeNodes.Select(item => item.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                : _activeRelations.SelectMany(item => new[] { item.SourceLayer, item.TargetLayer }).Where(item => !string.IsNullOrWhiteSpace(item)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            RefreshFilter();
        }
        finally { _refreshingProjection = false; }
    }

    [RelayCommand]
    private void ShowAllModules()
    {
        _hasUserSelectedProjection = true;
        SearchText = string.Empty;
        SelectedLayer = "All";
        SelectedGraphNode = null;
        SelectedGraphEdge = null;
        RollupDepth = _defaultRollupDepth;
        GraphProjection = "Build modules";
        _fitToView = true;
        RefreshProjection();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        SelectedLayer = "All";
        SelectedGraphNode = null;
        RefreshFilter();
    }

    [RelayCommand]
    private void SelectGraphNode(ArchitectureGraphNodeViewModel? node)
    {
        SelectedGraphNode = ReferenceEquals(SelectedGraphNode, node) ? null : node;
        RefreshFilter();
    }

    [RelayCommand]
    private void ZoomIn()
    {
        _fitToView = false;
        GraphZoom = Math.Min(
            MaximumGraphZoom,
            Math.Round(GraphZoom + GraphZoomStep, 2));
    }

    [RelayCommand]
    private void ZoomOut()
    {
        _fitToView = false;
        GraphZoom = Math.Max(
            MinimumGraphZoom,
            Math.Round(GraphZoom - GraphZoomStep, 2));
    }

    [RelayCommand]
    private void ResetGraphZoom()
    {
        _fitToView = false;
        GraphZoom = 1.0;
    }

    [RelayCommand]
    private void FitGraphToView()
    {
        _fitToView = true;
        ApplyFitZoom();
    }

    private void RefreshFilter()
    {
        var selectedNodeId = SelectedGraphNode?.Id;
        var baseDependencies = _activeRelations
            .Where(MatchesBaseFilter)
            .ToArray();

        var graphDependencies = selectedNodeId is null
            ? baseDependencies
            : baseDependencies.Where(dependency =>
                string.Equals(dependency.SourceId, selectedNodeId, StringComparison.Ordinal)
                || string.Equals(dependency.TargetId, selectedNodeId, StringComparison.Ordinal))
                .ToArray();

        BuildGraph(graphDependencies, selectedNodeId);

        if (selectedNodeId is not null)
        {
            var resolvedNode = GraphNodes.FirstOrDefault(node =>
                string.Equals(node.Id, selectedNodeId, StringComparison.Ordinal));

            if (resolvedNode is null)
            {
                SelectedGraphNode = null;
                graphDependencies = baseDependencies;
                BuildGraph(graphDependencies, null);
            }
            else
            {
                SelectedGraphNode = resolvedNode;
            }
        }

        FilteredDependencies = graphDependencies.Sum(dependency => dependency.RelationshipCount);
        VisibleNodeCount = GraphNodes.Count;
        HiddenNodeCount = Math.Max(0, _activeNodes.Count - VisibleNodeCount);
        HiddenRelationshipCount = Math.Max(0, TotalDependencies - FilteredDependencies);
    }

    private bool MatchesBaseFilter(GraphRelation dependency)
    {
        if (!string.Equals(SelectedLayer, "All", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(dependency.SourceLayer, SelectedLayer, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(dependency.TargetLayer, SelectedLayer, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        var query = SearchText.Trim();
        return Contains(dependency.Source, query)
            || Contains(dependency.Target, query)
            || Contains(dependency.SourceLayer, query)
            || Contains(dependency.TargetLayer, query)
            || Contains(dependency.DependencyType, query)
            || Contains(dependency.File, query);
    }

    private void BuildGraph(
        IReadOnlyCollection<GraphRelation> dependencies,
        string? selectedNodeId)
    {
        SelectedGraphEdge = null;
        GraphNodes.Clear();
        GraphEdges.Clear();
        GraphLayerHeaders.Clear();

        if (dependencies.Count == 0 && _activeNodes.Count == 0)
        {
            GraphWidth = 960;
            GraphHeight = 520;
            if (_fitToView)
                ApplyFitZoom();
            return;
        }

        var componentLayers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var componentNames = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var node in _activeNodes.Where(node =>
                     (selectedNodeId is null || node.Id == selectedNodeId)
                     && MatchesNodeFilter(node)))
        {
            AddLayer(node.Id, node.Name, node.Group, componentLayers, componentNames);
        }

        AddComponentLayers(dependencies, componentLayers, componentNames);

        var componentIds = componentLayers.Keys
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        var componentLayerNames = componentIds.ToDictionary(
            id => id,
            id => componentLayers[id].Count == 0
                ? "Unclassified"
                : string.Join(" · ", componentLayers[id].OrderBy(layer => layer, StringComparer.OrdinalIgnoreCase)),
            StringComparer.Ordinal);

        var orderedLayers = componentLayerNames.Values
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(layer => string.Equals(layer, "Unclassified", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(layer => layer, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var laneByNodeId = componentLayerNames.ToDictionary(
            pair => pair.Key,
            pair => orderedLayers.First(layer =>
                string.Equals(layer, pair.Value, StringComparison.OrdinalIgnoreCase)),
            StringComparer.Ordinal);
        var orderedLanes = DeterministicArchitectureGraphLayout.OrderWithinLanes(
            orderedLayers,
            laneByNodeId,
            dependencies.Select(dependency => (dependency.SourceId, dependency.TargetId)).ToArray());
        var clusteredLayout = DeterministicArchitectureGraphLayout.CreateClusteredLayout(
            orderedLayers,
            orderedLanes,
            dependencies.Select(dependency => (dependency.SourceId, dependency.TargetId)).ToArray(),
            ArchitectureGraphNodeViewModel.NodeWidth,
            ArchitectureGraphNodeViewModel.NodeHeight);

        var incomingCounts = dependencies
            .GroupBy(dependency => dependency.TargetId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(relation => relation.RelationshipCount), StringComparer.Ordinal);

        var outgoingCounts = dependencies
            .GroupBy(dependency => dependency.SourceId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(relation => relation.RelationshipCount), StringComparer.Ordinal);

        var nodeById = new Dictionary<string, ArchitectureGraphNodeViewModel>(StringComparer.Ordinal);

        foreach (var cluster in clusteredLayout.Clusters)
        {
            GraphLayerHeaders.Add(new ArchitectureGraphLayerHeaderViewModel(
                cluster.Name,
                cluster.Left,
                cluster.Top,
                cluster.Width,
                cluster.Height,
                cluster.NodeCount));
            var clusterNodes = orderedLanes.GetValueOrDefault(cluster.Name, []);
            foreach (var id in clusterNodes)
            {
                var name = componentNames[id];
                var position = clusteredLayout.NodePositions[id];
                var node = new ArchitectureGraphNodeViewModel(
                    id,
                    name,
                    cluster.Name,
                    incomingCounts.GetValueOrDefault(id),
                    outgoingCounts.GetValueOrDefault(id),
                    position.X,
                    position.Y,
                    GraphProjection switch
                    {
                        "Code containers" => "Code container",
                        "Architectural components" => "Architectural component",
                        _ => "Build module"
                    });

                GraphNodes.Add(node);
                nodeById.Add(id, node);
            }
        }

        var obstacles = nodeById.Values
            .Select(node => new Rect(
                node.Left,
                node.Top,
                ArchitectureGraphNodeViewModel.NodeWidth,
                ArchitectureGraphNodeViewModel.NodeHeight))
            .ToArray();

        foreach (var group in dependencies
            .GroupBy(dependency => (Source: dependency.SourceId, Target: dependency.TargetId), DependencyPairComparer.Instance)
            .OrderBy(group => group.Key.Source, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Target, StringComparer.Ordinal))
        {
            var ordered = group
                .OrderBy(item => item.Domain, StringComparer.Ordinal)
                .ThenBy(item => item.Scope, StringComparer.Ordinal)
                .ThenBy(item => item.GraphEdgeId, StringComparer.Ordinal)
                .ToArray();

            for (var index = 0; index < ordered.Length; index++)
            {
                var dependency = ordered[index];
                if (!nodeById.TryGetValue(dependency.SourceId, out var source)
                    || !nodeById.TryGetValue(dependency.TargetId, out var target))
                    continue;

                double left;
                double top;
                Geometry lineGeometry;
                Geometry arrowGeometry;

                var sourceBounds = new Rect(
                    source.Left,
                    source.Top,
                    ArchitectureGraphNodeViewModel.NodeWidth,
                    ArchitectureGraphNodeViewModel.NodeHeight);
                var targetBounds = new Rect(
                    target.Left,
                    target.Top,
                    ArchitectureGraphNodeViewModel.NodeWidth,
                    ArchitectureGraphNodeViewModel.NodeHeight);
                var routed = string.Equals(dependency.SourceId, dependency.TargetId, StringComparison.Ordinal)
                    ? DeterministicArchitectureGraphLayout.CreateSelfLoop(sourceBounds, index)
                    : DeterministicArchitectureGraphLayout.CreateRoute(
                        sourceBounds,
                        targetBounds,
                        obstacles,
                        index,
                        ordered.Length,
                        StringComparer.Ordinal.Compare(dependency.SourceId, dependency.TargetId) > 0);
                var normalized = DeterministicArchitectureGraphLayout.Normalize(
                    routed.Route,
                    routed.ArrowHead);
                left = normalized.Left;
                top = normalized.Top;
                lineGeometry = normalized.Route;
                arrowGeometry = normalized.Arrow;

                GraphEdges.Add(new ArchitectureGraphEdgeViewModel(
                    dependency.GraphEdgeId,
                    dependency.Domain,
                    dependency.Scope,
                    dependency.DependencyType,
                    dependency.SourceId,
                    dependency.TargetId,
                    source.Name,
                    target.Name,
                    dependency.RelationshipCount,
                    dependency.LeafEdgeIds,
                    dependency.Evidence,
                    dependency.EvidenceFiles,
                    ordered.Length,
                    left,
                    top,
                    lineGeometry,
                    arrowGeometry));
            }
        }

        var graphRight = GraphNodes.Count == 0
            ? GraphLeftMargin
            : GraphNodes.Max(node => node.Left + ArchitectureGraphNodeViewModel.NodeWidth);
        var graphBottom = GraphNodes.Count == 0
            ? GraphTopMargin
            : GraphNodes.Max(node => node.Top + ArchitectureGraphNodeViewModel.NodeHeight);

        foreach (var edge in GraphEdges)
        {
            graphRight = Math.Max(graphRight,
                edge.Left + Math.Max(edge.LineGeometry.Bounds.Right, edge.ArrowGeometry.Bounds.Right));
            graphBottom = Math.Max(graphBottom,
                edge.Top + Math.Max(edge.LineGeometry.Bounds.Bottom, edge.ArrowGeometry.Bounds.Bottom));
        }

        GraphWidth = Math.Max(clusteredLayout.Width, graphRight + 48);
        GraphHeight = Math.Max(clusteredLayout.Height, graphBottom + 48);

        if (_fitToView)
            ApplyFitZoom();
    }

    private bool MatchesNodeFilter(GraphNode node)
    {
        if (!string.Equals(SelectedLayer, "All", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(node.Group, SelectedLayer, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(SearchText)
            || Contains(node.Name, SearchText.Trim())
            || Contains(node.Group, SearchText.Trim());
    }

    private static void AddComponentLayers(
        IEnumerable<GraphRelation> dependencies,
        IDictionary<string, HashSet<string>> componentLayers,
        IDictionary<string, string> componentNames)
    {
        foreach (var dependency in dependencies)
        {
            AddLayer(dependency.SourceId, dependency.Source, dependency.SourceLayer, componentLayers, componentNames);
            AddLayer(dependency.TargetId, dependency.Target, dependency.TargetLayer, componentLayers, componentNames);
        }
    }

    private static void AddLayer(
        string componentId,
        string componentName,
        string? layer,
        IDictionary<string, HashSet<string>> componentLayers,
        IDictionary<string, string> componentNames)
    {
        if (!componentLayers.TryGetValue(componentId, out var layers))
        {
            layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            componentLayers.Add(componentId, layers);
            componentNames.Add(componentId, componentName);
        }

        if (!string.IsNullOrWhiteSpace(layer))
            layers.Add(layer.Trim());
    }

    private static StringComparer ModulePathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string? NormalizeModulePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    private static bool Contains(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    private sealed record GraphNode(string Id, string Name, string Group);

    private sealed record GraphRelation(
        string GraphEdgeId,
        string Domain,
        string Scope,
        string SourceId,
        string TargetId,
        string Source,
        string Target,
        string SourceLayer,
        string TargetLayer,
        string DependencyType,
        string File,
        IReadOnlyList<string> LeafEdgeIds,
        IReadOnlyList<ArchitectureGraphEvidenceReference> Evidence,
        IReadOnlyList<string> EvidenceFiles,
        int RelationshipCount);

    private sealed class DependencyPairComparer : IEqualityComparer<(string Source, string Target)>
    {
        public static DependencyPairComparer Instance { get; } = new();

        public bool Equals(
            (string Source, string Target) x,
            (string Source, string Target) y) =>
            StringComparer.Ordinal.Equals(x.Source, y.Source)
            && StringComparer.Ordinal.Equals(x.Target, y.Target);

        public int GetHashCode((string Source, string Target) value) =>
            HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(value.Source),
                StringComparer.Ordinal.GetHashCode(value.Target));
    }
}
