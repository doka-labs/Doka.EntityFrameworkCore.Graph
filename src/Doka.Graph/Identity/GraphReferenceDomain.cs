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

/// <summary>Retains exact nonsecret fields of a versioned provider address namespace.</summary>
/// <remarks>
/// Comparisons preserve ordinal spelling. Transport-specific qualification and execution-route validation
/// belong to the provider; an address is not a physical-store or incarnation attestation.
/// </remarks>
internal readonly record struct GraphStoreAddress
{
    /// <summary>Captures qualified fields without interpreting provider transport or routing policy.</summary>
    internal GraphStoreAddress(
        int format,
        string provider,
        string transport,
        string endpoint,
        uint? port,
        string database
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(format, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(transport);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentNullException.ThrowIfNull(database);

        Format = format;
        Provider = provider;
        Transport = transport;
        Endpoint = endpoint;
        Port = port;
        Database = database;
    }

    /// <summary>Gets the version of this address namespace's field interpretation.</summary>
    internal int Format { get; }

    /// <summary>Gets the provider namespace without relying on its process-local service identity.</summary>
    internal string Provider { get; }

    /// <summary>Gets the provider-qualified transport namespace.</summary>
    internal string Transport { get; }

    /// <summary>Gets the exact configured nonsecret endpoint spelling.</summary>
    internal string Endpoint { get; }

    /// <summary>Gets the qualified port, or null when this transport does not use one.</summary>
    internal uint? Port { get; }

    /// <summary>Gets exact database spelling, which may be empty for a provider-qualified transport.</summary>
    internal string Database { get; }
}
