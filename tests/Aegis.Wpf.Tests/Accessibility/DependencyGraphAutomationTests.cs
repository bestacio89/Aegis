using System.Threading;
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

            var viewport = GetVisualDescendants(view)
                .OfType<ScrollViewer>()
                .Single(scrollViewer => string.Equals(
                    scrollViewer.Name,
                    "GraphViewport",
                    StringComparison.Ordinal));
            var viewportPeer = UIElementAutomationPeer.CreatePeerForElement(viewport);
            viewportPeer.Should().NotBeNull();
            viewportPeer!.GetName().Should().Be("Dependency graph viewport");
            viewportPeer.GetHelpText().Should().Contain("Relationship Ledger");
        });
    }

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
