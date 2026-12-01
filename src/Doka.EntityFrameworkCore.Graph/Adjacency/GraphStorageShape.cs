namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates the full deterministic storage description from its lookup and FK digest.</summary>
/// <remarks>
/// Opaque behavior is symbolic metadata, never executable stored code or proof of semantic equivalence.
/// The Host coordinates opaque converter/filter changes as mapping migrations. Consumers compare the
/// complete UTF8 document; its digest never replaces canonical identity or complete decoder equality.
/// </remarks>
internal sealed record GraphStorageShape(
    int Format,
    string Document,
    string DigestHex
);
