namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Binds the native read platform to the shared graph query execution and result composition.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqliteGraphQueryExecutor : GraphRelationalEfQueryExecutor
{
    public override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";
    protected override GraphRelationalReadPlatform ReadPlatform => SqliteGraphReadPlatform.Instance;
}
