namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Preserves native EF services while installing the common protected Host-save pipeline.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PostgresGraphHostProofRegistration : IGraphHostProofRegistration
{
    private static readonly GraphRelationalHostProofPlatform s_native = new Platform();

    /// <inheritdoc />
    public string ProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";

    /// <inheritdoc />
    public void ApplyServices(
        IServiceCollection services
    )
    {
        services.AddEntityFrameworkNpgsql();
        GraphRelationalHostProofRegistration.Install(
            services,
            GetType(),
            ProviderName,
            typeof(NpgsqlDbContextOptionsBuilder).Assembly,
            s_native);
    }

    /// <summary>Accepts actual provider implementations, independently of Host-supplied wrapper names.</summary>
    internal sealed class Platform : GraphRelationalHostProofPlatform
    {
        internal override GraphRelationalReadPlatform ReadPlatform => PostgresGraphReadPlatform.Instance;

        internal override bool IsNativeCommand(
            DbCommand command
        ) => command.GetType() == typeof(NpgsqlCommand);

        internal override bool IsNativeParameter(
            DbParameter parameter
        ) => parameter.GetType() == typeof(NpgsqlParameter)
            || (parameter.GetType()
                    .IsGenericType
                && parameter
                    .GetType()
                    .GetGenericTypeDefinition()
                == typeof(NpgsqlParameter<>));

        // WHY: This protocol gate qualifies exact provider types, not arbitrary derived implementations.
        // ReSharper disable once OperatorIsCanBeUsed
        internal override bool IsNativeReader(
            DbDataReader reader
        ) => reader.GetType() == typeof(NpgsqlDataReader);
    }
}
