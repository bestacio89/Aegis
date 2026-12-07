using System.Windows;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Assigns stable positions to the currently visible sibling set.
/// Layout depends only on canonical node identity and labels.
/// </summary>
public sealed class ArchitectureExplorerLayout
{
    private const int ColumnCount = 3;
    private const double OriginX = 40;
    private const double OriginY = 40;
    private const double HorizontalSpacing = 340;
    private const double VerticalSpacing = 176;

    public IReadOnlyList<ArchitectureExplorerNodeViewModel> Arrange(
        IReadOnlyList<ArchitectureExplorerNodeViewModel> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        var ordered = nodes
            .OrderBy(node => node.Category, StringComparer.Ordinal)
            .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(node => node.Id, StringComparer.Ordinal)
            .ToArray();

        var arranged = new ArchitectureExplorerNodeViewModel[ordered.Length];

        for (var index = 0; index < ordered.Length; index++)
        {
            var column = index % ColumnCount;
            var row = index / ColumnCount;
            arranged[index] = ordered[index] with
            {
                Location = new Point(
                    OriginX + column * HorizontalSpacing,
                    OriginY + row * VerticalSpacing)
            };
        }

        return Array.AsReadOnly(arranged);
    }
}
