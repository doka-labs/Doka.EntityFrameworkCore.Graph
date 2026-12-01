namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the configured graph areas requested or inspected by validation.</summary>
[PublicAPI]
[Flags]
public enum GraphValidationAreas
{
    /// <summary>Checks configured node, endpoint, identity and direction invariants.</summary>
    Structure = 1,

    /// <summary>Checks applicable data, cost, availability and duration rules.</summary>
    ConfiguredValues = 2,

    /// <summary>Checks configured version and incarnation requirements.</summary>
    VersionProofs = 4,

    /// <summary>Checks the derived structures actually configured for the graph.</summary>
    ConfiguredDerivedStructures = 8,

    /// <summary>Requests all configured areas without enabling optional features.</summary>
    AllConfigured = Structure | ConfiguredValues | VersionProofs | ConfiguredDerivedStructures,
}
