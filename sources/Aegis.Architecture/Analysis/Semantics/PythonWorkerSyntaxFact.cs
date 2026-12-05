using System.Text.Json;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// A bounded, source-located Python syntax observation emitted by the isolated
/// CPython worker. It is not a resolved symbol or proof of runtime behavior.
/// </summary>
internal sealed record PythonWorkerSyntaxFact
{
    public required string Kind { get; init; }

    public required string Expression { get; init; }

    public string Scope { get; init; } = string.Empty;

    public bool IsConditional { get; init; }

    public string? Name { get; init; }

    public string? Callee { get; init; }

    public string? Receiver { get; init; }

    public string? Member { get; init; }

    public IReadOnlyList<JsonElement> LiteralArguments { get; init; } = [];

    public bool ArgumentsComplete { get; init; }

    public string? DeclarationIdentity { get; init; }

    public string? DeclarationKind { get; init; }

    public string? ParameterKind { get; init; }

    public bool? HasAnnotation { get; init; }

    public string? AnnotationExpression { get; init; }

    public bool? HasDefault { get; init; }

    public string? ArgumentKind { get; init; }

    public string? KeywordName { get; init; }

    public int? ArgumentCount { get; init; }

    public int? CallLine { get; init; }

    public int? CallColumn { get; init; }

    public string? TargetExpression { get; init; }

    public string? ValueExpression { get; init; }

    public string? Operator { get; init; }

    public int? Line { get; init; }

    public int? Column { get; init; }

    public int? EndLine { get; init; }

    public int? EndColumn { get; init; }
}
