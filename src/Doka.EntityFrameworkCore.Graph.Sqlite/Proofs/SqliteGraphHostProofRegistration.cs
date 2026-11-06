using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Preserves native EF services while installing the common protected Host-save pipeline.</summary>
internal sealed class SqliteGraphHostProofRegistration : IGraphHostProofRegistration
{
    private static readonly GraphRelationalHostProofPlatform s_native = new Platform();

    /// <inheritdoc />
    public string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";

    /// <inheritdoc />
    public void ApplyServices(
        IServiceCollection services
    )
    {
        services.AddEntityFrameworkSqlite();
        GraphRelationalHostProofRegistration.Install(
            services,
            GetType(),
            ProviderName,
            typeof(SqliteDbContextOptionsBuilder).Assembly,
            s_native);
    }

    /// <summary>Accepts actual provider implementations, independently of Host-supplied wrapper names.</summary>
    private sealed class Platform : GraphRelationalHostProofPlatform
    {
        internal override GraphRelationalReadPlatform ReadPlatform => SqliteGraphReadPlatform.Instance;

        internal override bool IsNativeCommand(
            DbCommand command
        ) =>
            command.GetType() == typeof(SqliteCommand);

        internal override bool IsNativeParameter(
            DbParameter parameter
        ) =>
            parameter.GetType() == typeof(SqliteParameter);

        internal override bool IsNativeReader(
            DbDataReader reader
        ) =>
            reader.GetType() == typeof(SqliteDataReader);
    }
}
