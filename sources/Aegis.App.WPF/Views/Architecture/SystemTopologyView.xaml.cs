using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Aegis.Wpf.ViewModels.Architecture;

namespace Aegis.Wpf.Views.Architecture;

public partial class SystemTopologyView : UserControl
{
    public SystemTopologyView()
    {
        InitializeComponent();

        TopologyEditor.SizeChanged += HandleTopologyEditorSizeChanged;
        TopologyWorkspace.SizeChanged += HandleTopologyWorkspaceSizeChanged;
        DataContextChanged += HandleDataContextChanged;
        Loaded += HandleLoaded;
    }

    private void HandleLoaded(object sender, RoutedEventArgs args)
    {
        UpdateViewportSize();
        UpdateInspectorWidth(TopologyWorkspace.ActualWidth);
    }

    private void HandleDataContextChanged(object sender, DependencyPropertyChangedEventArgs args) =>
        UpdateViewportSize();

    private void HandleTopologyEditorSizeChanged(object sender, SizeChangedEventArgs args) =>
        UpdateViewportSize();

    private void HandleTopologyWorkspaceSizeChanged(object sender, SizeChangedEventArgs args) =>
        UpdateInspectorWidth(args.NewSize.Width);

    private void HandleCopyInspectorContents(object sender, RoutedEventArgs args)
    {
        if (DataContext is not SystemTopologyViewModel viewModel)
        {
            InspectorCopyStatus.Text = "Inspector contents are unavailable.";
            return;
        }

        try
        {
            Clipboard.SetText(viewModel.InspectorContents, TextDataFormat.UnicodeText);
            InspectorCopyStatus.Text = "Inspector contents copied.";
        }
        catch (ExternalException)
        {
            InspectorCopyStatus.Text = "Clipboard is unavailable. Try copying again.";
        }
    }

    private void UpdateViewportSize()
    {
        if (DataContext is not SystemTopologyViewModel viewModel)
            return;

        viewModel.UpdateViewportSize(new Size(
            TopologyEditor.ActualWidth,
            TopologyEditor.ActualHeight));
    }

    private void UpdateInspectorWidth(double workspaceWidth)
    {
        if (!double.IsFinite(workspaceWidth) || workspaceWidth <= 0)
            return;

        var inspectorWidth = Math.Clamp(workspaceWidth * 0.24, 240, 380);
        TopologyWorkspace.ColumnDefinitions[2].Width = new GridLength(inspectorWidth);
    }
}
