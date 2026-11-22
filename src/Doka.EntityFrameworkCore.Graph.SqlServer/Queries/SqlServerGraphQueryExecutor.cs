namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Binds the native read platform to the shared graph query execution and result composition.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqlServerGraphQueryExecutor : GraphRelationalEfQueryExecutor
{
    public override string ProviderName => "Microsoft.EntityFrameworkCore.SqlServer";
    protected override GraphRelationalReadPlatform ReadPlatform => SqlServerGraphReadPlatform.Instance;
}
