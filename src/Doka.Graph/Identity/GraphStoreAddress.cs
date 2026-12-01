namespace Doka.Graph;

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
