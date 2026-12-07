using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Defines a stable, non-colour-only visual grammar for projected architecture relationships.
/// The mapping is presentation-only and does not infer relationship semantics.
/// </summary>
public static class ArchitectureRelationshipVisualGrammar
{
    public static DoubleCollection GetDashArray(string domain)
    {
        var values = domain switch
        {
            "Build" => new DoubleCollection([1, 2]),
            "DataAccess" => new DoubleCollection([5, 2]),
            "Configuration" => new DoubleCollection([7, 2, 1, 2]),
            "NativeSemantic" => new DoubleCollection(),
            _ => new DoubleCollection([3, 2])
        };
        values.Freeze();
        return values;
    }
}