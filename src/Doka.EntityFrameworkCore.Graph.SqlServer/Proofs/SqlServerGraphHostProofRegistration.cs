namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Preserves native EF services while installing the common protected Host-save pipeline.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqlServerGraphHostProofRegistration : IGraphHostProofRegistration
{
    private static readonly GraphRelationalHostProofPlatform s_native = new Platform();

    /// <inheritdoc />
    public string ProviderName => "Microsoft.EntityFrameworkCore.SqlServer";

    /// <inheritdoc />
    public void ApplyServices(
        IServiceCollection services
    )
    {
        services.AddEntityFrameworkSqlServer();

        GraphRelationalHostProofRegistration.Install(
            services,
            GetType(),
            ProviderName,
            typeof(SqlServerDbContextOptionsBuilder).Assembly,
            s_native);
    }

    /// <summary>Accepts actual provider implementations, independently of Host-supplied wrapper names.</summary>
    private sealed class Platform : GraphRelationalHostProofPlatform
    {
        internal override GraphRelationalReadPlatform ReadPlatform => SqlServerGraphReadPlatform.Instance;

        // WHY: This protocol gate qualifies exact provider types, not arbitrary derived implementations.
        // ReSharper disable once OperatorIsCanBeUsed
        internal override bool IsNativeCommand(
            DbCommand command
        ) => command.GetType() == typeof(SqlCommand);

        // WHY: This protocol gate qualifies exact provider types, not arbitrary derived implementations.
        // ReSharper disable once OperatorIsCanBeUsed
        internal override bool IsNativeParameter(
            DbParameter parameter
        ) => parameter.GetType() == typeof(SqlParameter);

        // WHY: This protocol gate qualifies exact provider types, not arbitrary derived implementations.
        // ReSharper disable once OperatorIsCanBeUsed
        internal override bool IsNativeReader(
            DbDataReader reader
        ) => reader.GetType() == typeof(SqlDataReader);
    }
}
