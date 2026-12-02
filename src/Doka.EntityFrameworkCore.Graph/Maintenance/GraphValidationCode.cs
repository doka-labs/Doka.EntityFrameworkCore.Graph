namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one stable validation issue category.</summary>
[PublicAPI]
public enum GraphValidationCode
{
    /// <summary>A required reference or endpoint violates the configured contract.</summary>
    ReferenceIntegrity,

    /// <summary>Logical edge identity, direction or simple-edge uniqueness is inconsistent.</summary>
    EdgeIdentity,

    /// <summary>A configured version or incarnation requirement is not satisfied.</summary>
    VersionProof,

    /// <summary>A configured derived relation differs from its authoritative source.</summary>
    DerivedState,

    /// <summary>A configured data, cost, availability or duration rule is violated.</summary>
    ConfiguredValues,

    /// <summary>A required Host or provider prerequisite prevents the described work.</summary>
    HostPrerequisite,
}
