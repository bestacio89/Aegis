using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Language-neutral documentation association evidence emitted by a language-native
/// syntax adapter. SymbolId is the opaque provider identity from the same semantic run.
/// </summary>
public sealed class SemanticDocumentationEvidence
{
    public string SymbolId { get; init; } = string.Empty;

    public string? FilePath { get; init; }

    public int? StartLine { get; init; }

    public int? StartColumn { get; init; }

    public SemanticDocumentationAssociationStatus AssociationStatus { get; init; } =
        SemanticDocumentationAssociationStatus.Unavailable;

    /// <summary>Stable syntax-family identifier, such as XmlDocumentation, Javadoc, KDoc or JSDoc.</summary>
    public string SyntaxKind { get; init; } = string.Empty;
}
