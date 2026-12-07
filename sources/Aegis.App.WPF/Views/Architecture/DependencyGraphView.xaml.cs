using System.Windows.Controls;
using Aegis.Wpf.ViewModels.Architecture;

namespace Aegis.Wpf.Views.Architecture;

public partial class DependencyGraphView : UserControl
{
    public DependencyGraphView()
    {
        InitializeComponent();
    }

    private void GraphViewport_OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (DataContext is DependencyGraphViewModel viewModel)
            viewModel.UpdateViewportSize(e.ViewportWidth, e.ViewportHeight);
    }
}
