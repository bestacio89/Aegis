namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes the semantic role of a declaration independently of the syntax
/// and compiler model used by its language adapter.
/// </summary>
public enum SemanticDeclarationRole
{
    Unknown = 0,
    Type = 1,
    Class = 2,
    Interface = 3,
    Record = 4,
    Enum = 5,
    Annotation = 6,
    Delegate = 7,
    Package = 8,
    Namespace = 9,
    Module = 10,
    Function = 11,
    Method = 12,
    Constructor = 13,
    Accessor = 14,
    Event = 15,
    Field = 16,
    Property = 17,
    Parameter = 18,
    RecordComponent = 19,
    LocalVariable = 20,
    Constant = 21,
    EnumMember = 22,
    TypeAlias = 23,
    Extension = 24,
    Other = 25
}
