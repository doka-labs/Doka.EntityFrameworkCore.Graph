namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Seals Sqlite workset mappings through the common final native-facet convention.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqliteGraphWorksetModelPolicy : GraphRelationalWorksetModelPolicy
{
    /// <summary>Selects the actual scoped native policy without replacing the provider convention pipeline.</summary>
    public SqliteGraphWorksetModelPolicy(
        IRelationalTypeMappingSource mappings,
        IEnumerable<IGraphProviderModelPolicy> policies
    ) : base(
        mappings,
        policies
            .OfType<SqliteGraphModelPolicy>()
            .Single(),
        SqliteGraphWorkspaceDialect.Instance) { }
}
