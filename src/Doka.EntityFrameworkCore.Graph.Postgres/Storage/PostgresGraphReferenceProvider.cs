using System.Data.Common;
using Npgsql;

namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Identifies one configured PostgreSQL route without resolving or retaining credentials.</summary>
internal sealed class PostgresGraphReferenceProvider : GraphRelationalReferenceProvider
{
    private const string Provider = "Npgsql.EntityFrameworkCore.PostgreSQL";
    private readonly GraphConnectionConfigurationCache<GraphStoreAddress> _configurations = new(ProjectConfiguration);

    /// <summary>Creates the EF provider service and its weak configured-route cache.</summary>
    public PostgresGraphReferenceProvider() { }

    internal override string ProviderName => Provider;

    internal override GraphStoreAddress CaptureAddress(
        DbContext context
    ) =>
        CaptureAddress(
            context.GetService<IRelationalConnection>()
                .DbConnection);

    internal override void ValidateExecutionAddress(
        GraphStoreAddress captured,
        DbConnection actualConnection,
        string? actualDatabase
    )
    {
        RequireSameAddress(captured, CaptureAddress(actualConnection));

        if (!StringComparer.Ordinal.Equals(captured.Database, actualDatabase))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The native PostgreSQL database differs from the graph's configured route.");
        }
    }

    private GraphStoreAddress CaptureAddress(
        DbConnection connection
    )
    {
        if (connection is not NpgsqlConnection native)
        {
            throw Unsupported();
        }

        return _configurations.Get(native, native.ConnectionString);
    }

    private static GraphStoreAddress ProjectConfiguration(
        string configuration
    )
    {
        var options = new NpgsqlConnectionStringBuilder(configuration);

        if (options.Multiplexing
            || string.IsNullOrWhiteSpace(options.Host)
            || options.Host.Contains(',')
            || string.IsNullOrWhiteSpace(options.Database))
        {
            throw Unsupported();
        }

        // WHY: One configured route is a semantic namespace, not a physical-server attestation.
        // Multiplexing cannot supply the operation's stable physical-session ownership contract.
        return new GraphStoreAddress(
            1,
            Provider,
            options.Host.StartsWith('/')
                ? "UNIX"
                : "TCP",
            options.Host,
            checked((uint)options.Port),
            options.Database);
    }

    private static GraphQueryException Unsupported() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "PostgreSQL graph references require one explicit endpoint and database without multiplexing.");
}
