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
    public void NodifyTopologyNodes_ExposeAccessibleControlsAndCannotBeDragged()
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

            buttons.Should().Contain(button =>
                AutomationProperties.GetName(button) == "Business: Payments");

            var itemContainers = GetVisualDescendants(view)
                .OfType<Nodify.ItemContainer>()
                .ToArray();

            itemContainers.Should().ContainSingle();
            itemContainers.Should().OnlyContain(container =>
                !container.IsDraggable && !container.IsSelectable);
        });
    }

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
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
