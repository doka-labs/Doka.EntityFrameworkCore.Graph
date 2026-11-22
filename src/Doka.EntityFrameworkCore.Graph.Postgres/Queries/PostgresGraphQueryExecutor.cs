namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Binds the native read platform to the shared graph query execution and result composition.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PostgresGraphQueryExecutor : GraphRelationalEfQueryExecutor
{
    public override string ProviderName => "Npgsql.EntityFrameworkCore.PostgreSQL";
    protected override GraphRelationalReadPlatform ReadPlatform => PostgresGraphReadPlatform.Instance;
}
