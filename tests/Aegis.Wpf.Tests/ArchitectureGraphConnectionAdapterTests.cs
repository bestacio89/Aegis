using System.IO;
using System.Threading;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Media;
using Aegis.Wpf.ViewModels.Architecture;
using Aegis.Wpf.Views.Architecture;
using Nodify;
using Xunit;

namespace Aegis.Wpf.Tests;

[Collection("WPF STA")]
public sealed class ArchitectureGraphConnectionAdapterTests
{
    [Fact]
    public void Edge_route_geometry_preserves_Aegis_route_and_arrowhead_in_graph_coordinates()
    {
        RunOnStaThread(() =>
        {
            var route = Geometry.Parse("M 0,10 L 40,10 L 40,30");
            var arrow = Geometry.Parse("M 40,30 L 35,24 L 45,24 Z");

            var edge = new ArchitectureGraphEdgeViewModel(
                "orders->billing:NativeSemantic:Production",
                "NativeSemantic",
                "Production",
                "Calls",
                "orders",
                "billing",
                "Orders",
                "Billing",
                3,
                ["leaf-1", "leaf-2"],
                [],
                ["src/Orders/Orders.cs"],
                1,
                120,
                80,
                route,
                arrow);

            Assert.Equal(new Rect(120, 90, 45, 20), edge.RouteGeometry.Bounds);
            Assert.Equal(new Point(120, 90), edge.SourcePoint);
            Assert.Equal(new Point(165, 110), edge.TargetPoint);
            Assert.Same(route, edge.LineGeometry);
            Assert.Same(arrow, edge.ArrowGeometry);
            Assert.Equal("orders->billing:NativeSemantic:Production", edge.GraphEdgeId);
            Assert.Equal(new[] { "leaf-1", "leaf-2" }, edge.ContributingLeafEdgeIds);
            Assert.Equal(0, edge.EvidenceCount);
        });
    }

    [Fact]
    public void Dependency_graph_uses_selectable_Nodify_connections_with_Aegis_geometry()
    {
        var xamlPath = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "Views",
            "Architecture",
            "DependencyGraphView.xaml");
        var document = System.Xml.Linq.XDocument.Load(xamlPath);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace nodify = "clr-namespace:Nodify;assembly=Nodify";

        var editor = Assert.Single(document.Descendants(nodify + "NodifyEditor"));
        Assert.Equal("{Binding GraphNodes}", (string?)editor.Attribute("ItemsSource"));
        Assert.Equal("{Binding GraphEdges}", (string?)editor.Attribute("Connections"));
        Assert.Equal("{Binding GraphLayerHeaders}", (string?)editor.Attribute("Decorators"));
        Assert.Equal("{Binding GraphZoom, Mode=TwoWay}", (string?)editor.Attribute("ViewportZoom"));
        Assert.Equal("{StaticResource AegisDependencyConnectionTemplate}", (string?)editor.Attribute("ConnectionTemplate"));
        Assert.Equal("{StaticResource GraphLayerHeaderTemplate}", (string?)editor.Attribute("DecoratorTemplate"));
        Assert.Equal("{Binding SelectedGraphEdge, Mode=TwoWay}", (string?)editor.Attribute("SelectedConnection"));

        var itemContainerStyle = Assert.Single(editor.Elements(nodify + "NodifyEditor.ItemContainerStyle")
            .SelectMany(element => element.Elements(presentation + "Style")));
        var itemSetters = itemContainerStyle.Elements(presentation + "Setter").ToArray();
        Assert.Contains(itemSetters, setter =>
            (string?)setter.Attribute("Property") == "Location"
            && (string?)setter.Attribute("Value") == "{Binding Location, Mode=OneWay}");
        Assert.Contains(itemSetters, setter =>
            (string?)setter.Attribute("Property") == "IsDraggable"
            && (string?)setter.Attribute("Value") == "False");
        Assert.Contains(itemSetters, setter =>
            (string?)setter.Attribute("Property") == "IsSelectable"
            && (string?)setter.Attribute("Value") == "False");

        var decoratorStyle = Assert.Single(editor.Elements(nodify + "NodifyEditor.DecoratorContainerStyle")
            .SelectMany(element => element.Elements(presentation + "Style")));
        var decoratorSetters = decoratorStyle.Elements(presentation + "Setter").ToArray();
        Assert.Contains(decoratorSetters, setter =>
            (string?)setter.Attribute("Property") == "IsHitTestVisible"
            && (string?)setter.Attribute("Value") == "False");
        Assert.Contains(decoratorSetters, setter =>
            (string?)setter.Attribute("Property") == "Focusable"
            && (string?)setter.Attribute("Value") == "False");

        Assert.Contains(decoratorSetters, setter =>
            (string?)setter.Attribute("Property") == "Location"
            && (string?)setter.Attribute("Value") == "{Binding Location, Mode=OneWay}");

        var connection = Assert.Single(document.Descendants()
            .Where(element => element.Name.LocalName == "AegisDependencyConnection"));
        Assert.Equal("{Binding RouteGeometry}", (string?)connection.Attribute("RouteGeometry"));
        Assert.Equal("True", (string?)connection.Attribute(nodify + "BaseConnection.IsSelectable"));
        Assert.Equal("{Binding IsSelected, Mode=TwoWay}", (string?)connection.Attribute(nodify + "BaseConnection.IsSelected"));
    }


    [Fact]
    public void Node_location_is_the_immutable_Aegis_graph_position_consumed_by_Nodify()
    {
        var node = new ArchitectureGraphNodeViewModel(
            "orders",
            "Orders",
            "Application",
            2,
            3,
            292,
            176);

        Assert.Equal(new Point(292, 176), node.Location);
        Assert.Equal(292, node.Left);
        Assert.Equal(176, node.Top);
        Assert.Equal("Orders, Application architecture node", node.AutomationName);
    }

    [Fact]
    public void Nodify_connection_adapter_uses_supplied_geometry_without_recomputing_it()
    {
        RunOnStaThread(() =>
        {
            var geometry = Geometry.Parse("M 10,10 L 60,10 L 60,40");
            var connection = new AegisDependencyConnection
            {
                RouteGeometry = geometry,
                Source = new Point(10, 10),
                Target = new Point(60, 40),
                StrokeThickness = 2.2
            };

            BaseConnection.SetIsSelectable(connection, true);
            BaseConnection.SetIsSelected(connection, true);

            Assert.Same(geometry, connection.RouteGeometry);
            Assert.True(BaseConnection.GetIsSelectable(connection));
            Assert.True(BaseConnection.GetIsSelected(connection));
            Assert.Equal(2.2, connection.StrokeThickness);
        });
    }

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
            throw new AggregateException("The Nodify connection adapter test failed on its STA thread.", failure);
    }
}
