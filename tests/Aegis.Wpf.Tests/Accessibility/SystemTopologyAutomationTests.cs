using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Aegis.Wpf.ViewModels.Architecture;
using Aegis.Wpf.Views.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

[Collection("WPF STA")]
public sealed class SystemTopologyAutomationTests
{
    [Fact]
    public void NodifyTopologyNodes_ExposeAccessibleControlsCannotBeDraggedAndRemainReadable()
    {
        RunOnSta(() =>
        {
            var application = Application.Current ?? new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };

            application.Resources.MergedDictionaries.Add(LoadTheme());

            var codeContainer = new SystemLandscapeCodeContainerViewModel(
                "w0-test-container",
                "Payments.Api",
                "C#",
                "Project",
                "ExplicitMapping",
                0.95,
                "Explicitly mapped test container.");
            var region = new SystemLandscapeRegionViewModel(
                "w0-test-region",
                "Payments",
                "Business",
                "Representative logical region used to exercise the Nodify node template.",
                [],
                [codeContainer],
                false);

            var landscape = new SystemLandscapeViewModel();
            landscape.RootRegions.Add(region);

            var viewModel = new SystemTopologyViewModel(landscape);
            var view = new SystemTopologyView
            {
                DataContext = viewModel
            };

            view.Measure(new Size(1280, 900));
            view.Arrange(new Rect(0, 0, 1280, 900));
            view.UpdateLayout();

            var buttons = GetVisualDescendants(view)
                .OfType<Button>()
                .ToArray();

            buttons.Should().NotBeEmpty();
            foreach (var button in buttons)
            {
                AutomationProperties.GetName(button).Should().NotBeNullOrWhiteSpace();
                var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                peer.Should().NotBeNull();
                peer!.GetName().Should().NotBeNullOrWhiteSpace();
            }

            var navigationButtons = buttons
                .Where(button => FindVisualAncestor<Nodify.NodifyEditor>(button) is null)
                .ToArray();

            navigationButtons.Should().NotBeEmpty();
            Assert.All(navigationButtons, button =>
            {
                var background = Assert.IsType<SolidColorBrush>(button.Background);
                var foreground = Assert.IsType<SolidColorBrush>(button.Foreground);
                var border = Assert.IsType<SolidColorBrush>(button.BorderBrush);

                background.Color.Should().Be(Color.FromRgb(0x16, 0x1D, 0x2E));
                var expectedForeground = button.IsEnabled
                    ? Color.FromRgb(0xE8, 0xED, 0xF4)
                    : Color.FromRgb(0x7C, 0x8D, 0xA6);
                foreground.Color.Should().Be(expectedForeground);
                border.Color.Should().Be(Color.FromRgb(0x64, 0x74, 0x8B));
            });

            var nodeButton = buttons.Single(button =>
                AutomationProperties.GetName(button) == "Business: Payments");
            nodeButton.Foreground.Should().BeOfType<SolidColorBrush>()
                .Which.Color.Should().Be(Color.FromRgb(0xE8, 0xED, 0xF4));

            var nodeBorder = FindVisualAncestor<Border>(nodeButton);
            nodeBorder.Should().NotBeNull();
            nodeBorder!.Background.Should().BeOfType<SolidColorBrush>()
                .Which.Color.Should().Be(Color.FromRgb(0x20, 0x2B, 0x40));
            nodeBorder.BorderBrush.Should().BeOfType<SolidColorBrush>()
                .Which.Color.Should().Be(Color.FromRgb(0x64, 0x74, 0x8B));
            viewModel.VisibleNodes.Single().NodeKind.Should()
                .Be(ArchitectureExplorerNodeKind.LogicalComponent);

            var itemContainers = GetVisualDescendants(view)
                .OfType<Nodify.ItemContainer>()
                .ToArray();

            itemContainers.Should().ContainSingle();
            itemContainers.Should().OnlyContain(container =>
                !container.IsDraggable && !container.IsSelectable);
        });
    }

    [Fact]
    public void InspectorWidth_AdaptsToAvailableWorkspaceWidth()
    {
        RunOnSta(() =>
        {
            var application = Application.Current ?? new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };

            application.Resources.MergedDictionaries.Add(LoadTheme());

            var view = new SystemTopologyView
            {
                DataContext = new SystemTopologyViewModel(new SystemLandscapeViewModel())
            };

            view.Measure(new Size(1280, 900));
            view.Arrange(new Rect(0, 0, 1280, 900));
            view.UpdateLayout();

            var workspace = view.FindName("TopologyWorkspace").Should().BeOfType<Grid>().Subject;
            var compactWidth = workspace.ColumnDefinitions[2].Width.Value;

            view.Measure(new Size(1800, 1000));
            view.Arrange(new Rect(0, 0, 1800, 1000));
            view.UpdateLayout();

            var expandedWidth = workspace.ColumnDefinitions[2].Width.Value;

            compactWidth.Should().BeInRange(240, 380);
            expandedWidth.Should().BeGreaterThan(compactWidth);
            expandedWidth.Should().BeLessThanOrEqualTo(380);
        });
    }

    private static ResourceDictionary LoadTheme() =>
        new()
        {
            Source = new Uri(
                "pack://application:,,,/Aegis.Wpf;component/Themes/Aegistheme.xaml",
                UriKind.Absolute)
        };

    private static T? FindVisualAncestor<T>(DependencyObject child)
        where T : DependencyObject
    {
        var current = VisualTreeHelper.GetParent(child);

        while (current is not null)
        {
            if (current is T ancestor)
                return ancestor;

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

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
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
