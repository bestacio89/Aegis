using System.Windows;
using System.Windows.Controls;
using Aegis.Wpf.ViewModels.Architecture;

namespace Aegis.Wpf.Views.Architecture;

public partial class DependencyGraphView : UserControl
{
    public DependencyGraphView()
    {
        InitializeComponent();
    }

    private void GraphViewport_OnLoaded(object sender, RoutedEventArgs e) =>
        UpdateViewportMeasurement(sender);

    private void GraphViewport_OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateViewportMeasurement(sender);

    private void GraphViewport_OnScrollChanged(object sender, ScrollChangedEventArgs e) =>
        UpdateViewportMeasurement(sender);

    private void UpdateViewportMeasurement(object sender)
    {
        if (sender is ScrollViewer viewport
            && DataContext is DependencyGraphViewModel viewModel)
        {
            viewModel.UpdateViewportSize(viewport.ViewportWidth, viewport.ViewportHeight);
        }
    }
}
