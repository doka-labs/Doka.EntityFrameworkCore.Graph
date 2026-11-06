using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Names an explicit configured SQL Server route without credentials or resolved aliases.</summary>
internal sealed class SqlServerGraphReferenceProvider : GraphRelationalReferenceProvider
{
    private const string Provider = "Microsoft.EntityFrameworkCore.SqlServer";
    private readonly GraphConnectionConfigurationCache<GraphStoreAddress> _configurations = new(ProjectConfiguration);

    /// <summary>Creates the EF provider service and its weak configured-route cache.</summary>
    public SqlServerGraphReferenceProvider() { }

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
                "The native SQL Server database differs from the graph's configured route.");
        }
    }

    private GraphStoreAddress CaptureAddress(
        DbConnection connection
    )
    {
        if (connection is not SqlConnection native)
        {
            throw Unsupported();
        }

        return _configurations.Get(native, native.ConnectionString);
    }

    private static GraphStoreAddress ProjectConfiguration(
        string configuration
    )
    {
        var options = new SqlConnectionStringBuilder(configuration);

        if (string.IsNullOrWhiteSpace(options.DataSource)
            || string.IsNullOrWhiteSpace(options.InitialCatalog)
            || options.FailoverPartner.Length != 0
            || options.AttachDBFilename.Length != 0
            || options.UserInstance)
        {
            throw Unsupported();
        }

        // WHY: Server/instance/port spelling stays in the configured-route namespace. No DNS,
        // credentials, resolved failover endpoint or native connection object enters the reference value.
        return new GraphStoreAddress(1, Provider, "SQLSERVER", options.DataSource, null, options.InitialCatalog);
    }

    private static GraphQueryException Unsupported() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "SQL Server graph references require an explicit server and database "
        + "without attach or failover-partner routing.");
}
