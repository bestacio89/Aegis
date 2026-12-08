using System.Windows;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Assigns stable positions to the currently visible sibling set using the
/// actual Nodify viewport dimensions. Layout remains a pure presentation projection.
/// </summary>
public sealed class ArchitectureExplorerLayout
{
    private const double DefaultViewportWidth = 1280;
    private const double DefaultViewportHeight = 800;
    private const double HorizontalInset = 32;
    private const double VerticalInset = 32;
    private const double MinimumCardWidth = 260;
    private const double MaximumCardWidth = 360;
    private const double ColumnGap = 32;
    private const double NodeHeight = 184;
    private const double MinimumRowSpacing = 224;
    private const double MaximumRowSpacing = 360;
    private const int MaximumColumnCount = 8;

    public IReadOnlyList<ArchitectureExplorerNodeViewModel> Arrange(
        IReadOnlyList<ArchitectureExplorerNodeViewModel> nodes,
        Size viewportSize)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        if (nodes.Count == 0)
            return Array.Empty<ArchitectureExplorerNodeViewModel>();

        var viewportWidth = NormalizeDimension(viewportSize.Width, DefaultViewportWidth);
        var viewportHeight = NormalizeDimension(viewportSize.Height, DefaultViewportHeight);
        var availableWidth = Math.Max(
            MinimumCardWidth,
            viewportWidth - (HorizontalInset * 2));

        var columnCount = Math.Clamp(
            (int)Math.Floor((availableWidth + ColumnGap) / (MinimumCardWidth + ColumnGap)),
            1,
            MaximumColumnCount);

        var cardWidth = Math.Clamp(
            (availableWidth - ((columnCount - 1) * ColumnGap)) / columnCount,
            MinimumCardWidth,
            MaximumCardWidth);

        var ordered = nodes
            .OrderBy(node => node.NodeKind)
            .ThenBy(node => node.Category, StringComparer.Ordinal)
            .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(node => node.Id, StringComparer.Ordinal)
            .ToArray();

        var rowCount = (int)Math.Ceiling(ordered.Length / (double)columnCount);
        var rowSpacing = rowCount <= 1
            ? 0
            : Math.Clamp(
                (viewportHeight - (VerticalInset * 2) - NodeHeight) / (rowCount - 1),
                MinimumRowSpacing,
                MaximumRowSpacing);

        var contentWidth = (columnCount * cardWidth) + ((columnCount - 1) * ColumnGap);
        var contentHeight = NodeHeight + ((rowCount - 1) * rowSpacing);
        var originX = Math.Max(HorizontalInset, (viewportWidth - contentWidth) / 2);
        var originY = Math.Max(VerticalInset, (viewportHeight - contentHeight) / 2);

        var arranged = new ArchitectureExplorerNodeViewModel[ordered.Length];

        for (var index = 0; index < ordered.Length; index++)
        {
            var column = index % columnCount;
            var row = index / columnCount;
            arranged[index] = ordered[index] with
            {
                CardWidth = cardWidth,
                Location = new Point(
                    originX + column * (cardWidth + ColumnGap),
                    originY + row * rowSpacing)
            };
        }

        return Array.AsReadOnly(arranged);
    }

    private static double NormalizeDimension(double value, double fallback) =>
        double.IsFinite(value) && value > 0
            ? value
            : fallback;
}
