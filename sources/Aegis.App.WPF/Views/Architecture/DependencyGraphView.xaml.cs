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

    private void GraphEditor_OnLoaded(object sender, RoutedEventArgs e) =>
        UpdateViewportMeasurement(sender);

    private void GraphEditor_OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateViewportMeasurement(sender);

    private void UpdateViewportMeasurement(object sender)
    {
        if (sender is FrameworkElement editor
            && DataContext is DependencyGraphViewModel viewModel)
        {
            viewModel.UpdateViewportSize(editor.ActualWidth, editor.ActualHeight);
        }
    }
}
