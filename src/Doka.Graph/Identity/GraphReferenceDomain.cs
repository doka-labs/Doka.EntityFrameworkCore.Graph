namespace Doka.Graph;

/// <summary>Shares an immutable definition and qualified store-address namespace between reference values.</summary>
/// <remarks>
/// This is semantic address data, not a context lifetime, permission, existence or version proof.
/// A provider supplies qualified fields; Core neither discovers a physical server nor normalizes aliases.
/// </remarks>
internal sealed class GraphReferenceDomain : IEquatable<GraphReferenceDomain>
{
    private readonly int _hashCode;

    /// <summary>Creates a semantic domain from the existing definition and native address authorities.</summary>
    internal GraphReferenceDomain(
        string definitionIdentity,
        GraphStoreAddress storeAddress
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(definitionIdentity);

        if (storeAddress.Format < 1)
        {
            throw new ArgumentException("The store address has not been initialized.", nameof(storeAddress));
        }

        DefinitionIdentity = definitionIdentity;
        StoreAddress = storeAddress;

        // WHY: Many references share this immutable domain; hashing their keys need not rehash its strings.
        _hashCode = HashCode.Combine(definitionIdentity, storeAddress);
    }

    /// <summary>Gets the existing mapping authority's semantic definition identity.</summary>
    internal string DefinitionIdentity { get; }

    /// <summary>Gets qualified address fields without a connection or secret-bearing configuration.</summary>
    internal GraphStoreAddress StoreAddress { get; }

    /// <inheritdoc />
    public bool Equals(
        GraphReferenceDomain? other
    ) => other is not null
        && StringComparer.Ordinal.Equals(DefinitionIdentity, other.DefinitionIdentity)
        && StoreAddress.Equals(other.StoreAddress);

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is GraphReferenceDomain other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _hashCode;
}
