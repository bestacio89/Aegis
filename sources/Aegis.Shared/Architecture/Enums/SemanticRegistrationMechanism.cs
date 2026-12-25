namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Normalized registration mechanisms observed by semantic providers. Values
/// describe the registration construct, not proof of runtime container state.
/// </summary>
public enum SemanticRegistrationMechanism
{
    Unknown = 0,

    /// <summary>A service type was explicitly associated with an implementation type.</summary>
    ExplicitTypeMapping = 1,

    /// <summary>A type was registered as its own service type.</summary>
    SelfRegistration = 2,

    /// <summary>An assembly, module, package, or equivalent scan was configured.</summary>
    AssemblyScanning = 3,

    /// <summary>A factory or delegate was supplied to create the service.</summary>
    Factory = 4,

    /// <summary>An existing instance was supplied to the container.</summary>
    Instance = 5
}
