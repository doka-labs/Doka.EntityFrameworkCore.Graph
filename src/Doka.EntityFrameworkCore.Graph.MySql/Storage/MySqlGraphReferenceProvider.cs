namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies one explicit TCP configured-address namespace without discovering backend identity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class MySqlGraphReferenceProvider : GraphReferenceProvider
{
    private const string NativeProviderName = "Doka.EntityFrameworkCore.MySql";

    private readonly GraphConnectionConfigurationCache<GraphStoreAddress> _configuredAddresses =
        new(ParseConfiguredAddress);

    /// <summary>Creates the native registration's weak configured-address projection owner.</summary>
    public MySqlGraphReferenceProvider() { }

    internal override string ProviderName => NativeProviderName;

    internal override GraphStoreAddress CaptureAddress(
        DbContext context
    ) => CaptureAddress(
        context.GetService<IRelationalConnection>()
            .DbConnection);

    internal override GraphReferenceComparison<TGraphKey> GetGraphReferenceComparison<TGraphKey>(
        GraphModelDescriptor descriptor
    )
    {
        GraphKeyDescriptor? key = null;

        // WHY: Walk the captured source declarations in order, preferring the instance source
        // while retaining the first qualified family as the fallback.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.GraphKey is not { } candidate)
            {
                continue;
            }

            key ??= candidate;

            if (source.Kind is GraphSourceKind.Instance)
            {
                key = candidate;

                break;
            }
        }

        if (key is not null
            && key.CanonicalType == typeof(TGraphKey))
        {
            // WHY: Identity consumption must use the same complete component conversions as native traversal.
            return MySqlGraphCanonicalComparer<TGraphKey>.GetReferenceComparison(descriptor, key);
        }

        if (key is null
            && descriptor.FixedInstanceKey is GraphInstanceKey<TGraphKey>)
        {
            var comparer = EqualityComparer<TGraphKey>.Default;

            return new GraphReferenceComparison<TGraphKey>(comparer.Equals, comparer, GraphSupport.Supported);
        }

        throw new GraphMappingException("The graph reference has no qualified complete instance-key binding.");
    }

    internal override void ValidateAddress(
        DbContext context,
        GraphStoreAddress captured
    ) => RequireSameAddress(captured, CaptureAddress(context));

    internal override void ValidateExecutionAddress(
        GraphStoreAddress captured,
        DbConnection actualConnection,
        string? actualDatabase
    )
    {
        RequireSameAddress(captured, CaptureAddress(actualConnection));

        if (!string.Equals(captured.Database, actualDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The native session database differs from the bound graph store.");
        }
    }

    /// <summary>Projects only allowlisted nonsecret public configuration from the actual native object.</summary>
    private GraphStoreAddress CaptureAddress(
        DbConnection connection
    )
    {
        if (connection is not MySqlConnection native)
        {
            throw UnsupportedAddress();
        }

        // WHY: Parsing immutable configuration is model work, not native session authority.
        // Weak configuration identity avoids retaining credentials or reparsing on each row check.
        var configured = _configuredAddresses.Get(native, native.ConnectionString);

        if (native.State is ConnectionState.Open
            && !string.Equals(native.Database, configured.Database, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The current native database differs from its configured address.");
        }

        return configured;
    }

    /// <summary>
    /// Parses only the explicit allowlisted route; the builder and credential-bearing text do not escape.
    /// </summary>
    private static GraphStoreAddress ParseConfiguredAddress(
        string configuration
    )
    {
        var settings = new MySqlConnectionStringBuilder(configuration);
        var endpoint = settings.Server;

        if (settings.ConnectionProtocol is not MySqlConnectionProtocol.Sockets
            || settings.ServerRedirectionMode is not MySqlServerRedirectionMode.Disabled
            || string.IsNullOrWhiteSpace(endpoint)
            || string.IsNullOrWhiteSpace(settings.Database)
            || endpoint.Contains(',')
            || endpoint.Contains('/')
            || endpoint.Contains('\\'))
        {
            throw UnsupportedAddress();
        }

        // WHY: This names the configured route, not a resolved server. Credentials, pooling and aliases
        // cannot change or silently broaden its ordinal identity, and no connection object escapes here.
        return new GraphStoreAddress(1, NativeProviderName, "TCP", endpoint, settings.Port, settings.Database);
    }

    private static void RequireSameAddress(
        GraphStoreAddress captured,
        GraphStoreAddress actual
    )
    {
        if (captured != actual)
        {
            throw new InvalidOperationException("The configured native address differs from the bound graph store.");
        }
    }

    private static GraphQueryException UnsupportedAddress() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "Graph references require one explicit TCP endpoint and database with server redirection disabled.");
}
