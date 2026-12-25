using System.IO;
using System.Threading;
using System.Xml.Linq;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using Xunit;

namespace Aegis.Wpf.Tests;

[Collection("WPF STA")]
public sealed class DependencyGraphViewModelTests
{
    [Fact]
    public void Selecting_an_edge_clears_node_selection_and_restores_the_unfiltered_graph()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("application", "Application", "Package", role: "Application"),
                    Code("domain", "Domain", "Package", role: "Domain"),
                    Code("infrastructure", "Infrastructure", "Package", role: "Infrastructure")
                ],
                [
                    Edge("leaf-1", "application", "domain"),
                    Edge("leaf-2", "application", "domain"),
                    Edge("leaf-3", "application", "domain"),
                    Edge("domain-infrastructure", "domain", "infrastructure")
                ],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            Assert.Equal(3, viewModel.GraphNodes.Count);
            Assert.Equal(2, viewModel.GraphEdges.Count);

            var originalNodePositions = viewModel.GraphNodes
                .OrderBy(node => node.Id, StringComparer.Ordinal)
                .Select(node => (node.Id, node.Left, node.Top))
                .ToArray();
            var selectedNode = viewModel.GraphNodes.Single(node => node.Name == "Application");
            viewModel.SelectGraphNodeCommand.Execute(selectedNode);
            Assert.Equal(3, viewModel.GraphNodes.Count);
            Assert.Equal(2, viewModel.GraphEdges.Count);
            Assert.Single(viewModel.GraphEdges.Where(edge => edge.IsHighlighted));
            Assert.Single(viewModel.GraphEdges.Where(edge => !edge.IsHighlighted));
            Assert.Equal(
                originalNodePositions,
                viewModel.GraphNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
                    .Select(node => (node.Id, node.Left, node.Top)));

            var selectedEdge = Assert.Single(viewModel.GraphEdges.Where(edge => edge.IsHighlighted));
            var selectedEdgeId = selectedEdge.GraphEdgeId;
            viewModel.SelectedGraphEdge = selectedEdge;

            Assert.Null(viewModel.SelectedGraphNode);
            Assert.Equal(3, viewModel.GraphNodes.Count);
            Assert.Equal(2, viewModel.GraphEdges.Count);
            Assert.Equal(selectedEdgeId, viewModel.SelectedGraphEdge?.GraphEdgeId);
            Assert.True(viewModel.SelectedGraphEdge!.IsSelected);
            Assert.Equal("Application", viewModel.SelectedGraphEdge.Source);
            Assert.Equal("Domain", viewModel.SelectedGraphEdge.Target);
            Assert.Equal("NativeSemantic", viewModel.SelectedGraphEdge.Domain);
            Assert.Equal("Production", viewModel.SelectedGraphEdge.Scope);
            Assert.Equal("Calls", viewModel.SelectedGraphEdge.RelationshipKind);
            Assert.Equal(3, viewModel.SelectedGraphEdge.RelationshipCount);
            Assert.Equal(new[] { "leaf-1", "leaf-2", "leaf-3" }, viewModel.SelectedGraphEdge.ContributingLeafEdgeIds);

            var infrastructureNode = viewModel.GraphNodes.Single(node => node.Name == "Infrastructure");
            viewModel.SelectedGraphNode = infrastructureNode;

            Assert.Null(viewModel.SelectedGraphEdge);
            Assert.True(infrastructureNode.IsSelected);
            Assert.All(viewModel.GraphEdges, edge => Assert.False(edge.IsSelected));
            Assert.Single(viewModel.GraphEdges.Where(edge => edge.IsHighlighted));
            Assert.Single(viewModel.GraphEdges.Where(edge => !edge.IsHighlighted));
        });
    }

    [Fact]
    public void Initial_graph_load_fits_large_architecture_to_viewport_and_manual_zoom_disables_auto_fit()
    {
        RunOnStaThread(() =>
        {
            var nodes = Enumerable.Range(0, 8)
                .Select(index => Module(
                    $"module:{index:D2}",
                    $"Module{index:D2}",
                    $"/repo/module-{index:D2}",
                    $"Layer{index:D2}"))
                .ToArray();
            var edges = Enumerable.Range(0, 7)
                .Select(index => Edge(
                    $"edge:{index:D2}",
                    $"module:{index:D2}",
                    $"module:{index + 1:D2}",
                    ArchitectureGraphEdgeDomain.Build,
                    ArchitectureRelationshipKind.BuildProjectReference))
                .ToArray();
            var projection = new ArchitectureGraphProjection(nodes, edges, []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.UpdateViewportSize(600, 400);
            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            Assert.True(viewModel.GraphZoom < 0.25);
            Assert.True(viewModel.ScaledGraphWidth <= 552);
            Assert.True(viewModel.ScaledGraphHeight <= 352);

            var fittedZoom = viewModel.GraphZoom;
            viewModel.ZoomInCommand.Execute(null);
            var manuallySelectedZoom = viewModel.GraphZoom;
            Assert.True(manuallySelectedZoom > fittedZoom);

            viewModel.UpdateViewportSize(900, 600);

            Assert.Equal(manuallySelectedZoom, viewModel.GraphZoom);
        });
    }

    [Fact]
    public void FitGraphToView_scales_canvas_without_changing_deterministic_node_positions()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("application", "Application", "Package", role: "Application"),
                    Code("domain", "Domain", "Package", role: "Domain")
                ],
                [Edge("application-domain", "application", "domain")],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            var originalPositions = viewModel.GraphNodes
                .OrderBy(node => node.Id, StringComparer.Ordinal)
                .Select(node => (node.Id, node.Left, node.Top))
                .ToArray();

            viewModel.UpdateViewportSize(1200, 700);
            viewModel.FitGraphToViewCommand.Execute(null);

            Assert.True(viewModel.GraphZoom > 1.0);
            Assert.True(viewModel.ScaledGraphWidth <= 1200);
            Assert.True(viewModel.ScaledGraphHeight <= 700);
            Assert.Equal(
                originalPositions,
                viewModel.GraphNodes
                    .OrderBy(node => node.Id, StringComparer.Ordinal)
                    .Select(node => (node.Id, node.Left, node.Top)));

            viewModel.ZoomInCommand.Execute(null);
            Assert.True(viewModel.GraphZoom > 1.0);

            viewModel.ZoomOutCommand.Execute(null);
            Assert.True(viewModel.GraphZoom > 1.0);

            viewModel.ResetGraphZoomCommand.Execute(null);
            Assert.Equal(1.0, viewModel.GraphZoom);

            Assert.False(viewModel.IsInspectorVisible);
            viewModel.IsInspectorVisible = true;
            Assert.True(viewModel.IsInspectorVisible);
        });
    }

    [Fact]
    public void DependencyGraphView_uses_explicit_dark_theme_states_for_all_selectors()
    {
        var xamlPath = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "Views",
            "Architecture",
            "DependencyGraphView.xaml");
        var document = XDocument.Load(xamlPath);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        var selectors = document.Descendants(presentation + "ComboBox").ToArray();
        Assert.Equal(3, selectors.Length);
        Assert.All(selectors, selector =>
            Assert.Equal(
                "{StaticResource GraphFilterComboBox}",
                (string?)selector.Attribute("Style")));

        var selectorStyle = Assert.Single(document.Descendants(presentation + "Style"),
            style => (string?)style.Attribute(xaml + "Key") == "GraphFilterComboBox");
        var comboTemplate = Assert.Single(selectorStyle.Descendants(presentation + "ControlTemplate"),
            template => (string?)template.Attribute("TargetType") == "{x:Type ComboBox}");
        Assert.Contains(comboTemplate.Descendants(presentation + "ContentPresenter"), presenter =>
            (string?)presenter.Attribute("TextElement.Foreground") == "{TemplateBinding Foreground}"
            && (string?)presenter.Attribute("Content") == "{TemplateBinding SelectionBoxItem}");
        Assert.Contains(comboTemplate.Descendants(presentation + "Popup"), popup =>
            (string?)popup.Attribute("IsOpen") == "{TemplateBinding IsDropDownOpen}");
        Assert.Contains(selectorStyle.Descendants(presentation + "TextBlock"), textBlock =>
            (string?)textBlock.Attribute("Foreground") == "{StaticResource Brush.TextPrimary}");
        Assert.Contains(selectorStyle.Descendants(presentation + "SolidColorBrush"), brush =>
            ((string?)brush.Attribute(xaml + "Key"))?.Contains("WindowBrushKey", StringComparison.Ordinal) == true);
        Assert.Contains(selectorStyle.Descendants(presentation + "SolidColorBrush"), brush =>
            ((string?)brush.Attribute(xaml + "Key"))?.Contains("WindowTextBrushKey", StringComparison.Ordinal) == true);

        var reset = Assert.Single(document.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Command") == "{Binding ShowAllModulesCommand}");
        Assert.Equal("Show all modules", (string?)reset.Attribute("Content"));

        var clusterTemplate = Assert.Single(document.Descendants(presentation + "DataTemplate"),
            template => (string?)template.Attribute(xaml + "Key") == "GraphLayerHeaderTemplate");
        var clusterBorder = Assert.Single(clusterTemplate.Descendants(presentation + "Border"));
        Assert.Equal("{StaticResource Brush.AccentStructural}", (string?)clusterBorder.Attribute("BorderBrush"));
        Assert.Null(clusterBorder.Attribute("Opacity"));
        Assert.Contains(clusterTemplate.Descendants(presentation + "TextBlock"), textBlock =>
            (string?)textBlock.Attribute("Foreground") == "{StaticResource Brush.TextPrimary}"
            && (string?)textBlock.Attribute("FontSize") == "12");

        var connectionTemplate = Assert.Single(document.Descendants(presentation + "DataTemplate"),
            template => (string?)template.Attribute(xaml + "Key") == "AegisDependencyConnectionTemplate");
        var connectionStyle = Assert.Single(connectionTemplate.Descendants(presentation + "Style"));
        Assert.Contains(connectionStyle.Elements(presentation + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "Opacity"
            && (string?)setter.Attribute("Value") == "0.82");
        Assert.Contains(connectionStyle.Descendants(presentation + "DataTrigger"), trigger =>
            (string?)trigger.Attribute("Binding") == "{Binding IsHighlighted}"
            && (string?)trigger.Attribute("Value") == "False"
            && trigger.Descendants(presentation + "Setter").Any(setter =>
                (string?)setter.Attribute("Property") == "Opacity"
                && (string?)setter.Attribute("Value") == "0.16"));
    }

    [Fact]
    public void DependencyGraphView_uses_distinct_code_container_and_build_module_node_shapes()
    {
        var xamlPath = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "Views",
            "Architecture",
            "DependencyGraphView.xaml");
        var document = XDocument.Load(xamlPath);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        var nodeStyle = Assert.Single(document.Descendants(presentation + "Style"),
            style => (string?)style.Attribute(xaml + "Key") == "GraphNodeButton");
        var nodeTemplate = Assert.Single(nodeStyle.Descendants(presentation + "ControlTemplate"));
        var silhouette = Assert.Single(nodeTemplate.Descendants(presentation + "Path"),
            path => (string?)path.Attribute(xaml + "Name") == "NodeSilhouette");
        var codeTrigger = Assert.Single(nodeTemplate.Descendants(presentation + "DataTrigger"),
            trigger => (string?)trigger.Attribute("Binding") == "{Binding NodeCategory}"
                && (string?)trigger.Attribute("Value") == "Code container");

        Assert.NotEqual(
            (string?)silhouette.Attribute("Data"),
            (string?)codeTrigger.Descendants(presentation + "Setter")
                .Single(setter => (string?)setter.Attribute("TargetName") == "NodeSilhouette"
                    && (string?)setter.Attribute("Property") == "Data")
                .Attribute("Value"));
        Assert.Contains(codeTrigger.Descendants(presentation + "Setter"), setter =>
            (string?)setter.Attribute("TargetName") == "NodeSilhouette"
            && (string?)setter.Attribute("Property") == "Fill"
            && (string?)setter.Attribute("Value") == "{StaticResource Brush.TopologyCodeSurface}");
        Assert.Contains(codeTrigger.Descendants(presentation + "Setter"), setter =>
            (string?)setter.Attribute("TargetName") == "NodeSilhouette"
            && (string?)setter.Attribute("Property") == "Stroke"
            && (string?)setter.Attribute("Value") == "{StaticResource Brush.TopologyCodeBorder}");
    }

    [Fact]
    public void Update_uses_unified_projection_and_keeps_graph_edges_identical_across_node_modes()
    {
        var projection = new ArchitectureGraphProjection(
            [
                Code("code:api", "Example.Api", "Namespace"),
                Code("code:domain", "Example.Domain", "Namespace"),
                Logical("logical:api", "Api", "Presentation"),
                Logical("logical:domain", "Domain", "Domain")
            ],
            [
                Edge("code-edge", "code:api", "code:domain"),
                Edge("logical-edge", "logical:api", "logical:domain")
            ],
            []);
        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

        Assert.Equal("Code containers", viewModel.GraphProjection);
        Assert.Single(viewModel.GraphEdges);
        Assert.Equal(1, viewModel.TotalDependencies);

        viewModel.GraphProjection = "Architectural components";

        Assert.Equal("ARCHITECTURAL COMPONENTS", viewModel.NodeCountLabel);
        Assert.Single(viewModel.GraphEdges);
        Assert.Equal(1, viewModel.TotalDependencies);
    }


    [Fact]
    public void ShowAllModules_resets_projection_and_all_dependent_filter_state()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Module("module:api", "Api", "/repo/api", "Presentation"),
                    Module("module:domain", "Domain", "/repo/domain", "Domain"),
                    Module("module:worker", "Worker", "/repo/worker", "Infrastructure"),
                    Code("code:api", "Example.Api", "Namespace", "C#", "/repo/api"),
                    Code("code:domain", "Example.Domain", "Namespace", "C#", "/repo/domain")
                ],
                [
                    Edge("build-reference", "module:api", "module:domain", ArchitectureGraphEdgeDomain.Build,
                        ArchitectureRelationshipKind.BuildProjectReference),
                    Edge("code-reference", "code:api", "code:domain")
                ],
                []);
            var options = new ArchitectureGraphViewOptions();
            var viewModel = new DependencyGraphViewModel(options);
            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            viewModel.GraphProjection = "Code containers";
            viewModel.SearchText = "Example";
            viewModel.SelectedLayer = viewModel.LayerFilters.First(layer => layer != "All");
            viewModel.RollupDepth = 3;
            viewModel.SelectGraphNodeCommand.Execute(viewModel.GraphNodes.First());
            viewModel.SelectedGraphEdge = viewModel.GraphEdges.First();

            viewModel.ShowAllModulesCommand.Execute(null);

            Assert.Equal("Build modules", viewModel.GraphProjection);
            Assert.Equal(3, viewModel.GraphNodes.Count);
            Assert.Single(viewModel.GraphEdges);
            Assert.Equal(string.Empty, viewModel.SearchText);
            Assert.Equal("All", viewModel.SelectedLayer);
            Assert.Equal(1, viewModel.RollupDepth);
            Assert.Null(viewModel.SelectedGraphNode);
            Assert.Null(viewModel.SelectedGraphEdge);
            Assert.Equal(1, viewModel.FilteredDependencies);
            Assert.Equal(1, viewModel.TotalDependencies);
        });
    }


    [Fact]
    public void Filter_drawer_starts_closed_and_hidden_counts_track_active_filtering()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Module("module:api", "Api", "/repo/api", "Presentation"),
                    Module("module:domain", "Domain", "/repo/domain", "Domain"),
                    Module("module:worker", "Worker", "/repo/worker", "Infrastructure")
                ],
                [
                    Edge("api-domain", "module:api", "module:domain", ArchitectureGraphEdgeDomain.Build,
                        ArchitectureRelationshipKind.BuildProjectReference),
                    Edge("domain-worker", "module:domain", "module:worker", ArchitectureGraphEdgeDomain.Build,
                        ArchitectureRelationshipKind.BuildProjectReference)
                ],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            Assert.False(viewModel.IsFilterDrawerOpen);
            Assert.Equal(3, viewModel.VisibleNodeCount);
            Assert.Equal(0, viewModel.HiddenNodeCount);
            Assert.Equal(2, viewModel.FilteredDependencies);
            Assert.Equal(0, viewModel.HiddenRelationshipCount);

            viewModel.IsFilterDrawerOpen = true;
            Assert.True(viewModel.IsFilterDrawerOpen);

            viewModel.SearchText = "Api";

            Assert.Equal(2, viewModel.VisibleNodeCount);
            Assert.Equal(1, viewModel.HiddenNodeCount);
            Assert.Equal(1, viewModel.FilteredDependencies);
            Assert.Equal(1, viewModel.HiddenRelationshipCount);

            viewModel.SearchText = "does-not-exist";

            Assert.Equal(0, viewModel.VisibleNodeCount);
            Assert.Equal(3, viewModel.HiddenNodeCount);
            Assert.Equal(0, viewModel.FilteredDependencies);
            Assert.Equal(2, viewModel.HiddenRelationshipCount);
        });
    }

    [Fact]
    public void Graph_nodes_expose_projection_specific_visual_identity_and_relationship_counts()
    {
        var projection = new ArchitectureGraphProjection(
            [
                Module("module:api", "Api", "/repo/api", "Presentation"),
                Module("module:domain", "Domain", "/repo/domain", "Domain"),
                Code("code:api", "Example.Api", "Namespace", "C#", "/repo/api"),
                Code("code:domain", "Example.Domain", "Namespace", "C#", "/repo/domain"),
                Logical("logical:api", "Api capability", "Presentation"),
                Logical("logical:domain", "Domain capability", "Domain")
            ],
            [
                Edge("build-edge", "module:api", "module:domain", ArchitectureGraphEdgeDomain.Build,
                    ArchitectureRelationshipKind.BuildProjectReference),
                Edge("code-edge", "code:api", "code:domain"),
                Edge("logical-edge", "logical:api", "logical:domain")
            ],
            []);
        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

        viewModel.GraphProjection = "Code containers";
        Assert.All(viewModel.GraphNodes, node => Assert.Equal("Code container", node.NodeCategory));
        Assert.All(viewModel.GraphNodes, node => Assert.Equal("⌘", node.PresentationGlyph));

        viewModel.GraphProjection = "Build modules";
        Assert.All(viewModel.GraphNodes, node => Assert.Equal("Build module", node.NodeCategory));
        Assert.All(viewModel.GraphNodes, node => Assert.Equal("▦", node.PresentationGlyph));

        viewModel.GraphProjection = "Architectural components";
        Assert.All(viewModel.GraphNodes, node => Assert.Equal("Architectural component", node.NodeCategory));
        Assert.All(viewModel.GraphNodes, node => Assert.Equal("◇", node.PresentationGlyph));
    }

    [Fact]
    public void Update_retains_isolated_build_modules_and_uses_only_projected_build_edges()
    {
        var projection = new ArchitectureGraphProjection(
            [
                Module("module:api", "Api", "/repo/api", "Presentation"),
                Module("module:domain", "Domain", "/repo/domain", "Domain"),
                Module("module:worker", "Worker", "/repo/worker", "Infrastructure")
            ],
            [Edge("project-reference", "module:api", "module:domain", ArchitectureGraphEdgeDomain.Build,
                ArchitectureRelationshipKind.BuildProjectReference)],
            []);
        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

        Assert.Equal("Build modules", viewModel.GraphProjection);
        Assert.Equal(3, viewModel.GraphNodes.Count);
        Assert.Single(viewModel.GraphEdges);
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "Worker");
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "Api");
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "Domain");
    }

    [Fact]
    public void Update_retains_polyglot_leaf_nodes_and_collapses_same_package_relationships_to_internal_counts()
    {
        var projection = new ArchitectureGraphProjection(
            [
                Code("csharp", "Api", "Project", "C#"),
                Code("typescript", "src", "Module", "TypeScript"),
                Code("java-web", "com.sample.orders.web", "Package", "Java", "/repo/java"),
                Code("java-persistence", "com.sample.orders.persistence", "Package", "Java", "/repo/java"),
                Code("java-billing", "com.sample.billing.api", "Package", "Java", "/repo/java")
            ],
            [
                Edge("cross-language", "csharp", "typescript"),
                Edge("same-package-group", "java-web", "java-persistence")
            ],
            []);
        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

        Assert.Equal(4, viewModel.GraphNodes.Count);
        Assert.Single(viewModel.GraphEdges);
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "Api");
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "src");
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "orders");
        Assert.Equal(1, viewModel.TotalDependencies);
    }

    [Fact]
    public void SelectingNode_preserves_the_graph_and_highlights_only_adjacent_relationships()
    {
        var projection = new ArchitectureGraphProjection(
            [
                Code("a", "A", "Package"),
                Code("b", "B", "Package"),
                Code("c", "C", "Package"),
                Code("d", "D", "Package"),
                Code("e", "E", "Package")
            ],
            [
                Edge("a-b", "a", "b"),
                Edge("b-c", "b", "c"),
                Edge("d-e", "d", "e")
            ],
            []);
        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });
        var originalNodeCount = viewModel.GraphNodes.Count;
        var originalEdgeCount = viewModel.GraphEdges.Count;
        var selected = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "B"));
        viewModel.SelectGraphNodeCommand.Execute(selected);

        Assert.Equal(selected.Id, viewModel.SelectedGraphNode?.Id);
        Assert.Equal(originalNodeCount, viewModel.GraphNodes.Count);
        Assert.Equal(originalEdgeCount, viewModel.GraphEdges.Count);
        Assert.Equal(3, viewModel.FilteredDependencies);
        Assert.Equal(2, viewModel.GraphEdges.Count(edge => edge.IsHighlighted));
        Assert.Single(viewModel.GraphEdges.Where(edge => !edge.IsHighlighted));

        viewModel.SelectGraphNodeCommand.Execute(selected);

        Assert.Null(viewModel.SelectedGraphNode);
        Assert.All(viewModel.GraphEdges, edge => Assert.True(edge.IsHighlighted));
    }

    [Fact]
    public void Update_uses_architectural_roles_from_graph_nodes_without_rebuilding_membership_maps()
    {
        var projection = new ArchitectureGraphProjection(
            [
                Code("domain", "sample.domain", "Package", "Java", role: "Domain"),
                Code("application", "sample.application", "Package", "Java", role: "Business"),
                Code("unknown", "sample.unknown", "Package", "Java")
            ],
            [Edge("application-domain", "application", "domain"), Edge("unknown-domain", "unknown", "domain")],
            []);
        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

        Assert.Contains(viewModel.GraphNodes, node => node.Name == "sample.domain" && node.Layer == "Domain");
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "sample.application" && node.Layer == "Business");
        Assert.Contains(viewModel.GraphNodes, node => node.Name == "sample.unknown" && node.Layer == "Package");
        Assert.Equal(2, viewModel.GraphEdges.Count);
    }

    [Fact]
    public void Depth_selector_updates_shared_rollup_state()
    {
        RunOnStaThread(() =>
        {
            var options = new ArchitectureGraphViewOptions();
            var graph = new DependencyGraphViewModel(options);
            var ledger = new RelationshipLedgerViewModel(options);
            var landscape = new SystemLandscapeViewModel(options);

            graph.RollupDepth = 2;

            Assert.Equal(2, ledger.RollupDepth);
            Assert.Equal(2, landscape.RollupDepth);
        });
    }

    [Fact]
    public void Context_preserves_original_module_package_relationships_in_ledger_while_system_topology_remains_containment_only()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("orders-web", "com.acme.orders.web", "Package", "Java", "/repo/orders"),
                    Code("orders-persistence", "com.acme.orders.persistence", "Package", "Java", "/repo/orders"),
                    Code("orders-billing", "com.vendor.billing.api", "Package", "Java", "/repo/billing"),
                    Code("sales-web", "com.other.sales.web", "Package", "Java", "/repo/sales"),
                    Code("sales-persistence", "com.other.sales.persistence", "Package", "Java", "/repo/sales"),
                    Code("sales-billing", "com.vendor.billing.api", "Package", "Java", "/repo/billing")
                ],
                [
                    Edge("orders-internal", "orders-web", "orders-persistence"),
                    Edge("orders-external", "orders-web", "orders-billing"),
                    Edge("sales-internal", "sales-web", "sales-persistence"),
                    Edge("sales-external", "sales-web", "sales-billing")
                ],
                []);
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = projection,
                ArchitectureComponents =
                [
                    Component("orders-web", "com.acme.orders.web"),
                    Component("orders-persistence", "com.acme.orders.persistence"),
                    Component("orders-billing", "com.vendor.billing.api"),
                    Component("sales-web", "com.other.sales.web"),
                    Component("sales-persistence", "com.other.sales.persistence"),
                    Component("sales-billing", "com.vendor.billing.api")
                ],
                SemanticAnalysisRuns =
                [
                    SpringBootRun("orders-run", "/repo/orders", "com.acme"),
                    SpringBootRun("sales-run", "/repo/sales", "com.other")
                ]
            };
            var options = new ArchitectureGraphViewOptions();
            var graph = new DependencyGraphViewModel(options);
            var ledger = new RelationshipLedgerViewModel(options);
            var landscape = new SystemLandscapeViewModel(options);

            graph.Update(context);
            ledger.Update(context);
            landscape.Update(context);

            const string expectedLabel = "Base package: resolved per module/language partition (3)";
            Assert.Equal(expectedLabel, graph.BasePackageLabel);
            Assert.Equal(expectedLabel, ledger.BasePackageLabel);
            Assert.Equal(expectedLabel, landscape.BasePackageLabel);

            var expectedRelationships = new[] { "orders->com.vendor.billing.api", "sales->com.vendor.billing.api" };
            Assert.Equal(
                expectedRelationships,
                graph.GraphEdges.Select(edge => $"{edge.Source}->{edge.Target}").OrderBy(value => value, StringComparer.Ordinal));
            var expectedLedgerRelationships = new[]
            {
                "orders->com.vendor.billing.api",
                "sales->com.vendor.billing.api"
            };
            Assert.Equal(
                expectedLedgerRelationships,
                ledger.Dependencies.Select(edge => $"{edge.Source}->{edge.Target}").OrderBy(value => value, StringComparer.Ordinal));
            Assert.Empty(ledger.Dependencies.Where(edge => edge.IsInternal));
            Assert.Equal(2, ledger.Dependencies.Count(edge => !edge.IsInternal));
            Assert.Empty(landscape.Relationships);
            Assert.Equal(4, landscape.UnpromotedRelationshipCount);
            Assert.Empty(landscape.TopologyEdges);
            Assert.Equal(
                new[] { "com.vendor.billing.api", "com.vendor.billing.api", "orders", "sales" },
                graph.GraphNodes.Select(node => node.Name).OrderBy(value => value, StringComparer.Ordinal));
        });
    }

    [Fact]
    public void Code_container_projection_excludes_intra_module_edges_at_every_package_depth()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("web", "shop.orders.web", "Package", "Java", "/repo/orders"),
                    Code("persistence", "shop.orders.persistence", "Package", "Java", "/repo/orders"),
                    Code("billing", "shop.billing.api", "Package", "Java", "/repo/billing")
                ],
                [
                    Edge("internal", "web", "persistence"),
                    Edge("external", "web", "billing")
                ],
                []);
            var context = new ProjectArchitectureContext { ArchitectureGraphProjection = projection };
            var options = new ArchitectureGraphViewOptions();
            var graph = new DependencyGraphViewModel(options);
            var ledger = new RelationshipLedgerViewModel(options);
            var landscape = new SystemLandscapeViewModel(options);

            graph.Update(context);
            graph.GraphProjection = "Code containers";
            ledger.Update(context);
            landscape.Update(context);

            Assert.Single(graph.GraphEdges);
            Assert.Single(ledger.Dependencies);
            Assert.Empty(ledger.Dependencies.Where(edge => edge.IsInternal));
            Assert.DoesNotContain(ledger.Dependencies, edge =>
                edge.ContributingLeafEdgeIds.Contains("internal", StringComparer.Ordinal));
            Assert.Empty(landscape.Relationships);
            Assert.Equal(2, landscape.UnpromotedRelationshipCount);

            options.Depth = 2;

            Assert.Single(graph.GraphEdges);
            Assert.DoesNotContain(
                graph.GraphEdges,
                edge => edge.ContributingLeafEdgeIds.Contains("internal", StringComparer.Ordinal));
            Assert.Contains(
                graph.GraphEdges,
                edge => edge.ContributingLeafEdgeIds.Contains("external", StringComparer.Ordinal));
            Assert.Single(ledger.Dependencies);
            Assert.DoesNotContain(
                ledger.Dependencies,
                edge => edge.ContributingLeafEdgeIds.Contains("internal", StringComparer.Ordinal));
            Assert.Empty(ledger.Dependencies.Where(edge => edge.IsInternal));
            Assert.Empty(landscape.Relationships);
            Assert.Equal(2, landscape.UnpromotedRelationshipCount);
        });
    }

    [Fact]
    public void Graph_ledger_and_landscape_preserve_distinct_scope_edges_with_identical_edge_ids()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [Module("module:a", "A", "/repo/a", "Service"), Module("module:b", "B", "/repo/b", "Service")],
                [
                    Edge("production-edge", "module:a", "module:b", ArchitectureGraphEdgeDomain.Build, ArchitectureRelationshipKind.BuildProjectReference),
                    Edge("self-edge", "module:a", "module:a", ArchitectureGraphEdgeDomain.Build, ArchitectureRelationshipKind.BuildProjectReference),
                    new ArchitectureGraphEdge
                    {
                        Id = "test-edge", SourceNodeId = "module:a", TargetNodeId = "module:b",
                        Domain = ArchitectureGraphEdgeDomain.Build, Scope = "Test", RelationshipCount = 2,
                        RelationshipKinds = [ArchitectureRelationshipKind.BuildModuleDependency]
                    }
                ],
                []);
            var context = new ProjectArchitectureContext { ArchitectureGraphProjection = projection };
            var options = new ArchitectureGraphViewOptions();
            var graph = new DependencyGraphViewModel(options);
            var ledger = new RelationshipLedgerViewModel(options);
            var landscape = new SystemLandscapeViewModel(options);

            graph.Update(context);
            ledger.Update(context);
            landscape.Update(context);

            var graphIds = graph.GraphEdges.Select(edge => edge.GraphEdgeId).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var ledgerIds = ledger.Dependencies.Select(edge => edge.GraphEdgeId).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.Equal(2, graphIds.Length);
            Assert.Equal(2, ledgerIds.Length);
            Assert.DoesNotContain(graph.GraphEdges, edge =>
                string.Equals(edge.SourceNodeId, edge.TargetNodeId, StringComparison.Ordinal));
            Assert.DoesNotContain(ledger.Dependencies, edge => edge.GraphEdgeId == "self-edge");
            Assert.Empty(landscape.Relationships);
            Assert.Empty(landscape.TopologyEdges);
            Assert.Equal(2, landscape.BuildModuleCount);
            Assert.Equal(0, landscape.UnpromotedRelationshipCount);
        });
    }

    [Fact]
    public void BuildGraph_uses_smooth_bezier_routes_when_the_direct_corridor_is_clear()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("source", "Source", "Package", role: "Application"),
                    Code("target", "Target", "Package", role: "Domain")
                ],
                [Edge("source-target", "source", "target")],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            var edge = Assert.Single(viewModel.GraphEdges);
            var path = edge.LineGeometry.ToString();

            Assert.Contains("C", path, StringComparison.Ordinal);
            Assert.True(edge.LineGeometry.Bounds.Height > 0);
            Assert.True(edge.LineGeometry.IsFrozen);
            Assert.True(edge.ArrowGeometry.IsFrozen);
        });
    }

    [Fact]
    public void BuildGraph_uses_compact_dependency_ranked_clusters_without_overlapping_nodes()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Logical("web", "Web", "Application"),
                    Logical("api", "API", "Application"),
                    Logical("domain", "Domain", "Domain"),
                    Logical("persistence", "Persistence", "Infrastructure"),
                    Logical("messaging", "Messaging", "Infrastructure")
                ],
                [
                    Edge("web-api", "web", "api"),
                    Edge("api-domain", "api", "domain"),
                    Edge("domain-persistence", "domain", "persistence"),
                    Edge("domain-messaging", "domain", "messaging")
                ],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            Assert.Equal(3, viewModel.GraphLayerHeaders.Count);
            Assert.All(viewModel.GraphLayerHeaders, cluster =>
            {
                Assert.True(cluster.Width > ArchitectureGraphNodeViewModel.NodeWidth);
                Assert.True(cluster.Height < viewModel.GraphHeight);
                Assert.True(cluster.NodeCount > 0);
            });

            var web = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "Web"));
            var api = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "API"));
            var domain = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "Domain"));
            var persistence = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "Persistence"));

            Assert.True(web.Left < domain.Left);
            Assert.True(api.Left < domain.Left);
            Assert.True(domain.Left < persistence.Left);

            var nodeBounds = viewModel.GraphNodes
                .Select(node => new System.Windows.Rect(
                    node.Left,
                    node.Top,
                    ArchitectureGraphNodeViewModel.NodeWidth,
                    ArchitectureGraphNodeViewModel.NodeHeight))
                .ToArray();
            for (var left = 0; left < nodeBounds.Length; left++)
            {
                for (var right = left + 1; right < nodeBounds.Length; right++)
                    Assert.False(nodeBounds[left].IntersectsWith(nodeBounds[right]));
            }

            var repeated = new DependencyGraphViewModel();
            repeated.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });
            Assert.Equal(
                viewModel.GraphNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
                    .Select(node => (node.Id, node.Left, node.Top)),
                repeated.GraphNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
                    .Select(node => (node.Id, node.Left, node.Top)));
            Assert.Equal(
                viewModel.GraphLayerHeaders.OrderBy(cluster => cluster.Name, StringComparer.Ordinal)
                    .Select(cluster => (cluster.Name, cluster.Left, cluster.Top, cluster.Width, cluster.Height)),
                repeated.GraphLayerHeaders.OrderBy(cluster => cluster.Name, StringComparer.Ordinal)
                    .Select(cluster => (cluster.Name, cluster.Left, cluster.Top, cluster.Width, cluster.Height)));
        });
    }

    [Fact]
    public void BuildGraph_ReducesCrossingsDeterministicallyWithinRoleClusters()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Logical("a1", "A1", "Application"),
                    Logical("a2", "A2", "Application"),
                    Logical("b1", "B1", "Infrastructure"),
                    Logical("b2", "B2", "Infrastructure")
                ],
                [
                    Edge("a1-b2", "a1", "b2"),
                    Edge("a2-b1", "a2", "b1")
                ],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            var b1 = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "B1"));
            var b2 = Assert.Single(viewModel.GraphNodes.Where(node => node.Name == "B2"));
            Assert.True(
                b2.Top < b1.Top
                || (Math.Abs(b2.Top - b1.Top) < 0.001 && b2.Left < b1.Left));
            Assert.Equal(2, viewModel.GraphLayerHeaders.Count);
            Assert.All(viewModel.GraphEdges, edge =>
            {
                Assert.True(edge.LineGeometry.IsFrozen);
                Assert.True(edge.ArrowGeometry.IsFrozen);
                Assert.True(edge.LineGeometry.Bounds.Width > 0);
                Assert.True(edge.ArrowGeometry.Bounds.Width > 0);
            });
        });
    }

    [Fact]
    public void BuildGraph_PreservesNodePlacementWhenRelationshipMultiplicityChanges()
    {
        RunOnStaThread(() =>
        {
            var nodes = new[]
            {
                Code("a1", "A1", "Package", role: "Application"),
                Code("a2", "A2", "Package", role: "Application"),
                Code("b1", "B1", "Package", role: "Infrastructure"),
                Code("b2", "B2", "Package", role: "Infrastructure")
            };
            var sparse = new ArchitectureGraphProjection(
                nodes,
                [Edge("a1-b2", "a1", "b2"), Edge("a2-b1", "a2", "b1")],
                []);
            var dense = new ArchitectureGraphProjection(
                nodes,
                [
                    new ArchitectureGraphEdge
                    {
                        Id = "a1-b2", SourceNodeId = "a1", TargetNodeId = "b2",
                        Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                        Scope = "Production", RelationshipCount = 500,
                        RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                    },
                    new ArchitectureGraphEdge
                    {
                        Id = "a2-b1", SourceNodeId = "a2", TargetNodeId = "b1",
                        Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                        Scope = "Production", RelationshipCount = 900,
                        RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                    }
                ],
                []);
            var sparseViewModel = new DependencyGraphViewModel();
            var denseViewModel = new DependencyGraphViewModel();

            sparseViewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = sparse });
            denseViewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = dense });

            Assert.Equal(
                sparseViewModel.GraphNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
                    .Select(node => (node.Id, node.Left, node.Top)),
                denseViewModel.GraphNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
                    .Select(node => (node.Id, node.Left, node.Top)));
        });
    }

    [Fact]
    public void Projection_modes_keep_code_containers_and_build_modules_as_independent_graphs()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("code-a", "sample.application", "Project", "C#", "/repo/Application.csproj"),
                    Code("code-b", "sample.domain", "Project", "C#", "/repo/Domain.csproj"),
                    Module("module-a", "Application.csproj", "/repo/Application.csproj", "Application"),
                    Module("module-b", "Domain.csproj", "/repo/Domain.csproj", "Domain")
                ],
                [
                    Edge("code-dependency", "code-a", "code-b"),
                    Edge("build-to-code", "module-a", "code-a",
                        ArchitectureGraphEdgeDomain.Build,
                        ArchitectureRelationshipKind.BuildProjectReference),
                    Edge("build-dependency", "module-a", "module-b",
                        ArchitectureGraphEdgeDomain.Build,
                        ArchitectureRelationshipKind.BuildProjectReference)
                ],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            viewModel.GraphProjection = "Code containers";

            Assert.Equal("Code containers", viewModel.GraphProjection);
            Assert.Equal(2, viewModel.GraphNodes.Count);
            Assert.Single(viewModel.GraphEdges);
            Assert.All(viewModel.GraphNodes, node =>
                Assert.Contains(node.Name, new[] { "sample.application", "sample.domain" }));
            Assert.All(viewModel.GraphEdges, edge => Assert.Equal("NativeSemantic", edge.Domain));
            var codeNodes = viewModel.GraphNodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
            Assert.True(codeNodes["leaf|code-a"].Left < codeNodes["leaf|code-b"].Left);
            Assert.NotEqual((codeNodes["leaf|code-a"].Left, codeNodes["leaf|code-a"].Top),
                (codeNodes["leaf|code-b"].Left, codeNodes["leaf|code-b"].Top));
            Assert.Equal(1, viewModel.TotalDependencies);

            var codeNodeIds = viewModel.GraphNodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);

            viewModel.GraphProjection = "Build modules";

            Assert.Equal(2, viewModel.GraphNodes.Count);
            Assert.Single(viewModel.GraphEdges);
            Assert.All(viewModel.GraphNodes, node =>
                Assert.Contains(node.Name, new[] { "Application.csproj", "Domain.csproj" }));
            var buildNodes = viewModel.GraphNodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
            Assert.True(buildNodes["leaf|build-module-a"].Left < buildNodes["leaf|build-module-b"].Left);
            Assert.NotEqual((buildNodes["leaf|build-module-a"].Left, buildNodes["leaf|build-module-a"].Top),
                (buildNodes["leaf|build-module-b"].Left, buildNodes["leaf|build-module-b"].Top));
            Assert.DoesNotContain(viewModel.GraphNodes, node => codeNodeIds.Contains(node.Id));
            Assert.All(viewModel.GraphEdges, edge => Assert.Equal("Build", edge.Domain));
            Assert.Equal(1, viewModel.TotalDependencies);
        });
    }

    [Fact]
    public void Build_module_projection_uses_discovered_architecture_type_instead_of_unclassified_fallback()
    {
        RunOnStaThread(() =>
        {
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [Module("api-module", "Orders.Api.csproj", "/repo/Orders.Api.csproj", "Project")],
                    [],
                    []),
                Modules =
                [
                    new ProjectModuleContext
                    {
                        Name = "Orders.Api",
                        Path = "/repo/Orders.Api.csproj",
                        Type = "Api"
                    }
                ]
            };
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(context);

            var node = Assert.Single(viewModel.GraphNodes);
            Assert.Equal("Api", node.Layer);
            Assert.DoesNotContain("Unclassified", node.Layer, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Code_container_projection_does_not_promote_ambiguous_module_ownership()
    {
        RunOnStaThread(() =>
        {
            var projection = new ArchitectureGraphProjection(
                [
                    Code("application-a", "sample.application.api", "Package", "Java", "/repo/application"),
                    Code("application-b", "sample.application.domain", "Package", "Java", "/repo/application"),
                    Code("domain", "sample.domain", "Package", "Java", "/repo/domain"),
                    Module("application-module", "application", "/repo/application", "Application"),
                    Module("domain-module", "domain", "/repo/domain", "Domain")
                ],
                [
                    Edge("application-domain-build", "application-module", "domain-module",
                        ArchitectureGraphEdgeDomain.Build,
                        ArchitectureRelationshipKind.BuildProjectReference)
                ],
                []);
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext { ArchitectureGraphProjection = projection });

            viewModel.GraphProjection = "Code containers";

            Assert.Equal("Code containers", viewModel.GraphProjection);
            Assert.Equal(3, viewModel.GraphNodes.Count);
            Assert.Empty(viewModel.GraphEdges);
            Assert.Equal(0, viewModel.TotalDependencies);

            viewModel.GraphProjection = "Build modules";

            Assert.Equal(2, viewModel.GraphNodes.Count);
            Assert.Single(viewModel.GraphEdges);
            Assert.Equal(1, viewModel.TotalDependencies);
        });
    }

    [Fact]
    public void Update_ReportsResponsibilityResolutionWithoutMisrepresentingKnownCodeBoundaries()
    {
        var context = new ProjectArchitectureContext
        {
            ArchitectureGraphProjection = new ArchitectureGraphProjection(
                [Code("orders-project", "Orders.Api", "Project", "C#", "/repo/Orders.Api")],
                [],
                []),
            ArchitectureComponents =
            [
                new ArchitectureComponentContext
                {
                    Id = "orders-project",
                    Name = "Orders.Api",
                    QualifiedName = "Orders.Api",
                    Language = "C#",
                    ComponentKind = "Project",
                    ProductionSymbolCount = 3
                }
            ],
            ArchitecturalComponents =
            [
                new ArchitecturalComponentContext { Id = "orders-domain", Name = "Orders domain" }
            ],
            ArchitecturalComponentMemberships =
            [
                new ArchitecturalComponentMembership
                {
                    CodeComponentId = "orders-project",
                    ArchitecturalComponentId = "orders-domain",
                    ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                    Confidence = 1
                },
                new ArchitecturalComponentMembership
                {
                    CodeComponentId = "orders-project",
                    ClassificationSource = ArchitectureClassificationSource.Unclassified,
                    Confidence = 0
                }
            ]
        };

        var viewModel = new DependencyGraphViewModel();
        viewModel.Update(context);

        Assert.Contains("Responsibility resolution:", viewModel.ResponsibilityResolutionSummary);
        Assert.Contains("0/1", viewModel.ResponsibilityResolutionSummary);
        Assert.Contains("1 unresolved", viewModel.ResponsibilityResolutionSummary);
    }

    [Theory]
    [InlineData("Build modules")]
    [InlineData("Code containers")]
    public void Entity_graph_projections_render_independent_nodes_without_category_decorators(string projectionName)
    {
        RunOnStaThread(() =>
        {
            var nodes = new[]
            {
                Module("build-api", "Api.csproj", "/repo/Api", "Api"),
                Module("build-domain", "Domain.csproj", "/repo/Domain", "Domain"),
                Module("build-tests", "Tests.csproj", "/repo/Tests", "Tests"),
                Code("code-api", "Api.Controllers", "Package", module: "/repo/Api"),
                Code("code-domain", "Domain.Entities", "Package", module: "/repo/Domain"),
                Code("code-tests", "Api.Tests", "Package", module: "/repo/Tests")
            };
            var viewModel = new DependencyGraphViewModel();
            viewModel.Update(new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(nodes, [], [])
            });

            if (projectionName == "Code containers")
                viewModel.GraphProjection = projectionName;

            Assert.Empty(viewModel.GraphLayerHeaders);
            Assert.Equal(3, viewModel.GraphNodes.Count);
            Assert.All(viewModel.GraphNodes, node =>
                Assert.StartsWith(
                    projectionName == "Build modules" ? "leaf|build-" : "leaf|code-",
                    node.Id,
                    StringComparison.Ordinal));
            Assert.Equal(
                viewModel.GraphNodes.Count,
                viewModel.GraphNodes.Select(node => node.Id).Distinct(StringComparer.Ordinal).Count());
        });
    }

    [Fact]
    public void Cluster_layout_keeps_architecture_lanes_non_overlapping_with_readable_clearance()
    {
        RunOnStaThread(() =>
        {
            var roles = new[]
            {
                "Tests",
                "Api",
                "Consumer",
                "Presentation",
                "Application",
                "Project",
                "Infrastructure",
                "Contracts",
                "Domain"
            };
            var nodes = roles
                .Select((role, index) => Logical(
                    $"node:{index:D2}",
                    $"{role}Component",
                    role))
                .ToArray();
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(nodes, [], [])
            });
            viewModel.GraphProjection = "Architectural components";

            var headers = viewModel.GraphLayerHeaders.OrderBy(header => header.Top).ToArray();
            Assert.Equal(roles.Length, headers.Length);

            for (var index = 1; index < headers.Length; index++)
            {
                Assert.True(
                    headers[index].Top >= headers[index - 1].Top + headers[index - 1].Height + 71.9,
                    $"Architecture clusters '{headers[index - 1].Name}' and '{headers[index].Name}' do not retain the required vertical clearance.");
            }

            foreach (var node in viewModel.GraphNodes)
            {
                var header = Assert.Single(headers.Where(item => item.Name == node.Layer));
                Assert.True(node.Left >= header.Left + 20);
                Assert.True(node.Top >= header.Top + 42);
                Assert.True(node.Left + ArchitectureGraphNodeViewModel.NodeWidth <= header.Left + header.Width - 20);
                Assert.True(node.Top + ArchitectureGraphNodeViewModel.NodeHeight <= header.Top + header.Height - 18);
            }
        });
    }

    private static ArchitectureComponentContext Component(string id, string qualifiedName) =>
        new()
        {
            Id = id,
            Name = qualifiedName.Split('.').Last(),
            QualifiedName = qualifiedName,
            Language = "Java",
            ComponentKind = "Package"
        };

    private static SemanticAnalysisRun SpringBootRun(
        string runId,
        string projectPath,
        string applicationPackage) =>
        new()
        {
            RunId = runId,
            Language = "Java",
            ProjectPath = projectPath,
            Symbols =
            [
                new SemanticSymbol
                {
                    Id = "application",
                    Name = "Application",
                    QualifiedName = applicationPackage + ".Application",
                    ContainerName = applicationPackage
                },
                new SemanticSymbol
                {
                    Id = "spring-annotation",
                    Name = "SpringBootApplication",
                    QualifiedName = "org.springframework.boot.autoconfigure.SpringBootApplication"
                }
            ],
            Relationships =
            [
                new SemanticRelationship
                {
                    Id = "application-annotation",
                    SourceSymbolId = "application",
                    TargetSymbolId = "spring-annotation",
                    Kind = SemanticRelationshipKind.UsesAnnotation
                }
            ]
        };

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new AggregateException("The dependency graph ViewModel test failed on its STA thread.", failure);
    }

    private static ArchitectureGraphNode Code(
        string id, string name, string kind, string? language = "C#", string? module = null,
        string? role = null) =>
        new()
        {
            Id = id,
            Name = name,
            Kind = ArchitectureGraphNodeKind.CodeComponent,
            ComponentKind = kind,
            Language = language,
            ModulePath = module ?? $"/repo/{id.Replace(':', '-')}",
            ArchitecturalRole = role
        };

    private static ArchitectureGraphNode Logical(string id, string name, string role) =>
        new() { Id = id, Name = name, Kind = ArchitectureGraphNodeKind.LogicalComponent, ComponentKind = role };

    private static ArchitectureGraphNode Module(string id, string name, string path, string role) =>
        new() { Id = id, Name = name, Kind = ArchitectureGraphNodeKind.BuildModule, ModulePath = path, ComponentKind = role };

    private static ArchitectureGraphEdge Edge(
        string id, string source, string target,
        ArchitectureGraphEdgeDomain domain = ArchitectureGraphEdgeDomain.NativeSemantic,
        ArchitectureRelationshipKind kind = ArchitectureRelationshipKind.Calls) =>
        new()
        {
            Id = id, SourceNodeId = source, TargetNodeId = target, Domain = domain,
            Scope = "Production", RelationshipCount = 1, RelationshipKinds = [kind]
        };
}