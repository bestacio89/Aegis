namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Exposes the system inventory projection independently from its topology presentation.
/// Both views consume the same architecture snapshot projection.
/// </summary>
public sealed class SystemOverviewViewModel
{
    public SystemOverviewViewModel(SystemLandscapeViewModel landscape)
    {
        Landscape = landscape ?? throw new ArgumentNullException(nameof(landscape));
    }

    public SystemLandscapeViewModel Landscape { get; }
}
