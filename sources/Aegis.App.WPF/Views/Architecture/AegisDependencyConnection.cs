using System.Windows;
using System.Windows.Media;
using Nodify;

namespace Aegis.Wpf.Views.Architecture;

/// <summary>
/// Renders an Aegis-owned, precomputed dependency route inside Nodify's selectable
/// connection layer. Nodify supplies selection and keyboard navigation only;
/// it does not calculate or mutate architecture geometry.
/// </summary>
public sealed class AegisDependencyConnection : BaseConnection
{
    public static readonly DependencyProperty RouteGeometryProperty =
        DependencyProperty.Register(
            nameof(RouteGeometry),
            typeof(Geometry),
            typeof(AegisDependencyConnection),
            new FrameworkPropertyMetadata(
                Geometry.Empty,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry RouteGeometry
    {
        get => (Geometry)GetValue(RouteGeometryProperty);
        set => SetValue(RouteGeometryProperty, value);
    }

    protected override Geometry DefiningGeometry => RouteGeometry;

    protected override ((Point ArrowStartSource, Point ArrowStartTarget), (Point ArrowEndSource, Point ArrowEndTarget))
        DrawLineGeometry(StreamGeometryContext context, Point source, Point target)
    {
        // RouteGeometry is authoritative. Source and Target are supplied only for
        // Nodify's keyboard focus/navigation metadata and are never used to redraw it.
        return ((source, target), (source, target));
    }
}
