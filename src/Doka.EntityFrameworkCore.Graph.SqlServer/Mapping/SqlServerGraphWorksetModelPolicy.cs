namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Seals SqlServer workset mappings through the common final native-facet convention.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqlServerGraphWorksetModelPolicy : GraphRelationalWorksetModelPolicy
{
    /// <summary>Selects the actual scoped native policy without replacing the provider convention pipeline.</summary>
    public SqlServerGraphWorksetModelPolicy(
        IRelationalTypeMappingSource mappings,
        IEnumerable<IGraphProviderModelPolicy> policies
    ) : base(
        mappings,
        policies
            .OfType<SqlServerGraphModelPolicy>()
            .Single(),
        SqlServerGraphWorkspaceDialect.Instance) { }
}
