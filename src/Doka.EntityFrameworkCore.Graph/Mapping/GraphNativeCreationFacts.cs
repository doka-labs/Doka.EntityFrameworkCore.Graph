namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains insertion facts independently of the declared input's provenance.</summary>
internal sealed record GraphNativeCreationFacts(
    bool HasServerDefault,
    bool IsComputed,
    bool IsServerIdentity,
    bool RejectsSuppliedIdentity,
    PropertySaveBehavior BeforeSaveBehavior
);
