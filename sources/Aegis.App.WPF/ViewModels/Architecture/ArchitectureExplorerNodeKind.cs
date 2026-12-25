namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Identifies the visual treatment of an explorer node.
/// This is a WPF presentation concern, not an architecture classification.
/// </summary>
public enum ArchitectureExplorerNodeKind
{
    SystemRoot,
    LogicalComponent,
    CodeContainer,
    Collection,
    UnresolvedResponsibilityGroup,
    UnresolvedCodeContainer,
    BuildModule,
    ExternalResource
}
