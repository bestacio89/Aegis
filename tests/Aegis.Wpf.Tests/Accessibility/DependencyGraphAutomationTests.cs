using System.IO;
using System.Threading;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using Aegis.Wpf.Views.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

[Collection("WPF STA")]
public sealed class DependencyGraphAutomationTests
{
    [Fact]
    public void DependencyGraphControls_ExposeStableAutomationNamesAndHelpText()
    {
        RunOnSta(() =>
        {
            var application = Application.Current ?? new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };

            application.Resources.MergedDictionaries.Add(LoadTheme());

            var viewModel = new DependencyGraphViewModel();
            viewModel.Update(CreateContext());

            var view = new DependencyGraphView
            {
                DataContext = viewModel
            };

            view.Measure(new Size(1440, 1000));
            view.Arrange(new Rect(0, 0, 1440, 1000));
            view.UpdateLayout();

            viewModel.IsFilterDrawerOpen.Should().BeFalse(
                "the filter drawer must remain closed until the user requests it");

            viewModel.IsFilterDrawerOpen = true;
            view.UpdateLayout();

            var controls = GetVisualDescendants(view)
                .OfType<Control>()
                .Where(control => control is Button or ComboBox or TextBox)
                .ToArray();

            controls.Should().NotBeEmpty();

            var automationNames = controls
                .Select(control => UIElementAutomationPeer.CreatePeerForElement(control))
                .Where(peer => peer is not null)
                .Select(peer => peer!.GetName())
                .ToArray();

            automationNames.Should().Contain(
                [
                    "Graph projection",
                    "Search dependency graph",
                    "Filter by architecture layer",
                    "Package rollup depth",
                    "Clear dependency graph filters",
                    "Show all modules",
                    "Zoom out dependency graph",
                    "Zoom in dependency graph",
                    "Fit dependency graph to view",
                    "Reset dependency graph zoom"
                ]);

            Assert.All(controls, control =>
            {
                var peer = UIElementAutomationPeer.CreatePeerForElement(control);
                Assert.NotNull(peer);
                Assert.False(
                    string.IsNullOrWhiteSpace(peer!.GetName()),
                    $"Interactive graph control '{control.GetType().Name}' must have a stable accessible name.");
            });

            var inspectorToggle = GetVisualDescendants(view)
                .OfType<ToggleButton>()
                .Single(toggle =>
                    UIElementAutomationPeer.CreatePeerForElement(toggle)?.GetName()
                    == "Toggle component inspector");
            var inspectorTogglePeer = UIElementAutomationPeer.CreatePeerForElement(inspectorToggle);
            inspectorTogglePeer.Should().NotBeNull();
            inspectorTogglePeer!.GetName().Should().Be("Toggle component inspector");

            var graphNode = viewModel.GraphNodes.Should().ContainSingle().Which;
            var graphNodeButton = controls
                .OfType<Button>()
                .Single(control =>
                    control.DataContext is ArchitectureGraphNodeViewModel node
                    && string.Equals(node.Id, graphNode.Id, StringComparison.Ordinal));

            var graphNodePeer = UIElementAutomationPeer.CreatePeerForElement(graphNodeButton);
            graphNodePeer.Should().NotBeNull();
            graphNodePeer!.GetName().Should().Be(graphNode.AutomationName);
            graphNodePeer.GetHelpText().Should().Contain(graphNode.Id);
            graphNodePeer.GetHelpText().Should().Contain("Incoming relationships");
            graphNodeButton.IsTabStop.Should().BeTrue();

            var graphEditor = GetVisualDescendants(view)
                .OfType<FrameworkElement>()
                .Single(element => string.Equals(
                    element.Name,
                    "GraphEditor",
                    StringComparison.Ordinal));
            var graphEditorPeer = UIElementAutomationPeer.CreatePeerForElement(graphEditor);
            graphEditorPeer.Should().NotBeNull();
            graphEditorPeer!.GetName().Should().Be("Dependency graph editor");
            graphEditorPeer.GetHelpText().Should().Contain("Read-only architecture dependency map");
            graphEditorPeer.GetHelpText().Should().Contain("Aegis owns node positions");
        });
    }

    [Fact]
    public void DependencyGraphEdgeInspector_Renders_selected_edge_context()
    {
        RunOnSta(() =>
        {
            var application = Application.Current ?? new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            application.Resources.MergedDictionaries.Add(LoadTheme());

            var viewModel = new DependencyGraphViewModel();
            viewModel.Update(CreateRelationshipContext());
            viewModel.IsInspectorVisible = true;
            viewModel.SelectedGraphEdge = Assert.Single(viewModel.GraphEdges);

            var view = new DependencyGraphView
            {
                DataContext = viewModel
            };

            view.Measure(new Size(1440, 1000));
            view.Arrange(new Rect(0, 0, 1440, 1000));
            view.UpdateLayout();

            var edgeInspector = view.FindName("EdgeInspectorPanel") as StackPanel;
            edgeInspector.Should().NotBeNull();
            edgeInspector!.Visibility.Should().Be(Visibility.Visible);

            var emptyInspector = view.FindName("EmptyInspectorPanel") as StackPanel;
            emptyInspector.Should().NotBeNull();
            emptyInspector!.Visibility.Should().Be(Visibility.Collapsed);

            var renderedText = GetVisualDescendants(view)
                .OfType<TextBlock>()
                .Select(block => block.Text)
                .ToArray();

            renderedText.Should().Contain("Source.Module");
            renderedText.Should().Contain("Target.Module");
            renderedText.Should().Contain("BuildProjectReference");
            renderedText.Should().Contain("Build");
            renderedText.Should().Contain("Production");
            renderedText.Should().Contain("leaf-edge-001");
            renderedText.Should().Contain("No evidence occurrences were supplied.");
            renderedText.Should().Contain("No evidence files were supplied.");
            renderedText.Should().Contain("leaf|source-module->leaf|target-module:Build:Production");
        });
    }

    [Fact]
    public void DependencyGraph_nodes_use_projection_specific_architecture_silhouettes()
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

        var silhouette = Assert.Single(
            document.Descendants(presentation + "Path"),
            path => (string?)path.Attribute(xaml + "Name") == "NodeSilhouette");

        Assert.Equal(
            "M 12,0 H 212 L 224,12 V 88 L 212,100 H 12 L 0,88 V 12 Z",
            (string?)silhouette.Attribute("Data"));

        Assert.DoesNotContain(
            document.Descendants(presentation + "Border"),
            border => (string?)border.Attribute(xaml + "Name") == "NodeBorder");

        var categoryGeometries = document
            .Descendants(presentation + "DataTrigger")
            .Where(trigger =>
                (string?)trigger.Attribute("Binding") == "{Binding NodeCategory}")
            .Select(trigger => new
            {
                Category = (string?)trigger.Attribute("Value"),
                Geometry = trigger
                    .Descendants(presentation + "Setter")
                    .Where(setter =>
                        (string?)setter.Attribute("TargetName") == "NodeSilhouette"
                        && (string?)setter.Attribute("Property") == "Data")
                    .Select(setter => (string?)setter.Attribute("Value"))
                    .SingleOrDefault()
            })
            .Where(item => item.Geometry is not null)
            .ToDictionary(item => item.Category!, item => item.Geometry!);

        Assert.Equal(2, categoryGeometries.Count);
        Assert.NotEqual(
            (string?)silhouette.Attribute("Data"),
            categoryGeometries["Code container"]);
        Assert.NotEqual(
            (string?)silhouette.Attribute("Data"),
            categoryGeometries["Architectural component"]);
        Assert.NotEqual(
            categoryGeometries["Code container"],
            categoryGeometries["Architectural component"]);

        Assert.Contains(
            document.Descendants(presentation + "TextBlock"),
            block => (string?)block.Attribute("Text") == "{Binding NodeCategory}");
        Assert.Contains(
            document.Descendants(presentation + "TextBlock"),
            block => (string?)block.Attribute("Text") == "{Binding Name}");
        Assert.Contains(
            document.Descendants(presentation + "TextBlock"),
            block => (string?)block.Attribute("Text")
                == "{Binding RelationshipCount, StringFormat={}{0:N0} REL}");
    }

    [Fact]
    public void DependencyGraph_allows_fit_zoom_for_large_architecture_maps()
    {
        var xamlPath = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "Views",
            "Architecture",
            "DependencyGraphView.xaml");
        var document = XDocument.Load(xamlPath);
        XNamespace nodify = "clr-namespace:Nodify;assembly=Nodify";
        var editor = Assert.Single(document.Descendants(nodify + "NodifyEditor"));

        Assert.Equal("0.05", (string?)editor.Attribute("MinViewportZoom"));
        Assert.Equal("2.0", (string?)editor.Attribute("MaxViewportZoom"));
    }

    [Fact]
    public void DependencyGraph_uses_compact_role_cluster_decorators()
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

        var clusterTemplate = Assert.Single(document.Descendants(presentation + "DataTemplate"),
            template => (string?)template.Attribute(xaml + "Key") == "GraphLayerHeaderTemplate");
        var root = Assert.Single(clusterTemplate.Elements(presentation + "Grid"));
        Assert.Equal("{Binding Width}", (string?)root.Attribute("Width"));
        Assert.Equal("{Binding Height}", (string?)root.Attribute("Height"));
        Assert.Equal("{Binding AutomationName}", (string?)root.Attribute("AutomationProperties.Name"));

        var boundary = Assert.Single(root.Elements(presentation + "Border"));
        Assert.Equal("14", (string?)boundary.Attribute("CornerRadius"));
        Assert.Equal("{StaticResource Brush.AccentStructural}", (string?)boundary.Attribute("BorderBrush"));

        Assert.Contains(clusterTemplate.Descendants(presentation + "TextBlock"), block =>
            (string?)block.Attribute("Text") == "{Binding Name}");
        Assert.Contains(clusterTemplate.Descendants(presentation + "TextBlock"), block =>
            (string?)block.Attribute("Text") == "{Binding NodeCount, StringFormat='{}{0:N0} nodes'}");

        var decoratorStyle = Assert.Single(document.Descendants(presentation + "Style"),
            style => (string?)style.Attribute("TargetType") == "{x:Type nodify:DecoratorContainer}");
        Assert.Contains(decoratorStyle.Elements(presentation + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "IsHitTestVisible"
            && (string?)setter.Attribute("Value") == "False");
        Assert.Contains(decoratorStyle.Elements(presentation + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "Location"
            && (string?)setter.Attribute("Value") == "{Binding Location, Mode=OneWay}");
    }

    [Fact]
    public void DependencyGraph_uses_canvas_first_layout_with_an_on_demand_filter_drawer()
    {
        var xamlPath = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "Views",
            "Architecture",
            "DependencyGraphView.xaml");
        var document = System.Xml.Linq.XDocument.Load(xamlPath);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        var drawer = Assert.Single(document.Descendants(presentation + "Border"),
            border => (string?)border.Attribute(xaml + "Name") == "FilterDrawer");
        Assert.Contains(drawer.Descendants(presentation + "DataTrigger"), trigger =>
            (string?)trigger.Attribute("Binding") == "{Binding IsFilterDrawerOpen}"
            && (string?)trigger.Attribute("Value") == "True");
        Assert.Contains(document.Descendants(presentation + "ToggleButton"), toggle =>
            (string?)toggle.Attribute("Content") == "Filters"
            && (string?)toggle.Attribute("IsChecked") == "{Binding IsFilterDrawerOpen, Mode=TwoWay}");

        Assert.Contains(drawer.Descendants(presentation + "TextBlock"), block =>
            (string?)block.Attribute("Text") == "{Binding HiddenNodeCount, StringFormat='{}{0:N0} hidden'}");
        Assert.Contains(drawer.Descendants(presentation + "TextBlock"), block =>
            (string?)block.Attribute("Text") == "{Binding HiddenRelationshipCount, StringFormat='{}{0:N0} hidden'}");

        var editor = Assert.Single(document.Descendants(XName.Get("NodifyEditor", "clr-namespace:Nodify;assembly=Nodify")));
        Assert.Equal("GraphEditor", (string?)editor.Attribute(xaml + "Name"));
    }

    [Fact]
    public void DependencyGraphEdgeInspector_exposes_direction_relationship_and_evidence_bindings()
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

        var inspector = Assert.Single(document.Descendants(presentation + "Border"),
            border => (string?)border.Attribute(xaml + "Name") == "GraphInspector");
        var bindings = inspector.Descendants(presentation + "TextBlock")
            .Select(block => (string?)block.Attribute("Text"))
            .Where(value => value is not null)
            .ToArray();

        Assert.Contains("{Binding SelectedGraphEdge.Source}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.Target}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.RelationshipKind}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.Domain}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.Scope}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.RelationshipCount, StringFormat='{}{0:N0}'}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.BundleMemberCount, StringFormat='{}{0:N0}'}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.ContributingLeafEdgeIdsLabel}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.EvidenceDetails, TargetNullValue='No evidence occurrences were supplied.'}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.EvidenceFilesLabel}", bindings);
        Assert.Contains("{Binding SelectedGraphEdge.GraphEdgeId}", bindings);
    }

    private static ProjectArchitectureContext CreateRelationshipContext() =>
        new()
        {
            ArchitectureGraphProjection = new ArchitectureGraphProjection(
                [
                    new ArchitectureGraphNode
                    {
                        Id = "source-module",
                        Name = "Source.Module",
                        Kind = ArchitectureGraphNodeKind.BuildModule,
                        ModulePath = "/repo/Source.Module"
                    },
                    new ArchitectureGraphNode
                    {
                        Id = "target-module",
                        Name = "Target.Module",
                        Kind = ArchitectureGraphNodeKind.BuildModule,
                        ModulePath = "/repo/Target.Module"
                    }
                ],
                [
                    new ArchitectureGraphEdge
                    {
                        Id = "leaf-edge-001",
                        SourceNodeId = "source-module",
                        TargetNodeId = "target-module",
                        Domain = ArchitectureGraphEdgeDomain.Build,
                        Scope = "Production",
                        RelationshipCount = 2,
                        RelationshipKinds = [ArchitectureRelationshipKind.BuildProjectReference],

                    }
                ],
                [])
        };

    private static ProjectArchitectureContext CreateContext() =>
        new()
        {
            ArchitectureGraphProjection = new ArchitectureGraphProjection(
                [
                    new ArchitectureGraphNode
                    {
                        Id = "module:orders-api",
                        Name = "Orders.Api",
                        Kind = ArchitectureGraphNodeKind.BuildModule,
                        ModulePath = "/repo/Orders.Api",
                        ComponentKind = "API"
                    }
                ],
                [],
                [])
        };

    private static ResourceDictionary LoadTheme() =>
        new()
        {
            Source = new Uri(
                "pack://application:,,,/Aegis.Wpf;component/Themes/Aegistheme.xaml",
                UriKind.Absolute)
        };

    private static IEnumerable<DependencyObject> GetVisualDescendants(DependencyObject root)
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(root);

        while (pending.TryPop(out var current))
        {
            yield return current;

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var index = childCount - 1; index >= 0; index--)
                pending.Push(VisualTreeHelper.GetChild(current, index));
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}