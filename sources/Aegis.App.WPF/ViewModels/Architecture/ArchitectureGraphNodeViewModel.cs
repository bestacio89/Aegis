using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Aegis.Wpf.ViewModels.Architecture;

public sealed partial class ArchitectureGraphNodeViewModel : ObservableObject
{
    public const double NodeWidth = 224;
    public const double NodeHeight = 100;

    public ArchitectureGraphNodeViewModel(
        string id,
        string name,
        string layer,
        int incomingCount,
        int outgoingCount,
        double left,
        double top,
        string nodeCategory = "Build module")
    {
        Id = id;
        Name = name;
        Layer = layer;
        IncomingCount = incomingCount;
        OutgoingCount = outgoingCount;
        Left = left;
        Top = top;
        NodeCategory = nodeCategory;
    }

    public string Id { get; }

    public string Name { get; }

    public string Layer { get; }

    public string NodeCategory { get; }

    public string PresentationGlyph => NodeCategory switch
    {
        "Code container" => "⌘",
        "Architectural component" => "◇",
        _ => "▦"
    };

    public int IncomingCount { get; }

    public int OutgoingCount { get; }

    public int RelationshipCount => IncomingCount + OutgoingCount;

    public string AutomationName => $"{Name}, {Layer} architecture node";

    public string AutomationHelpText =>
        $"Architecture graph node. Layer: {Layer}. Incoming relationships: {IncomingCount:N0}. "
        + $"Outgoing relationships: {OutgoingCount:N0}. Total relationships: {RelationshipCount:N0}. "
        + $"Stable identity: {Id}.";

    public double Left { get; }

    public double Top { get; }

    /// <summary>
    /// Immutable graph-space position assigned by Aegis deterministic layout.
    /// Nodify consumes this value but cannot move the node.
    /// </summary>
    public Point Location => new(Left, Top);

    [ObservableProperty]
    private bool isSelected;
}
