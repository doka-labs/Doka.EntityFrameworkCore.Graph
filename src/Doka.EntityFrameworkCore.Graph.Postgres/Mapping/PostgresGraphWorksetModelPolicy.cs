namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Seals Postgres workset mappings through the common final native-facet convention.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PostgresGraphWorksetModelPolicy : GraphRelationalWorksetModelPolicy, IConventionSetPlugin
{
    private readonly IRelationalTypeMappingSource _mappings;

    /// <summary>Selects the actual scoped native policy without replacing the provider convention pipeline.</summary>
    public PostgresGraphWorksetModelPolicy(
        IRelationalTypeMappingSource mappings,
        IEnumerable<IGraphProviderModelPolicy> policies
    ) : base(
        mappings,
        policies
            .OfType<PostgresGraphModelPolicy>()
            .Single(),
        PostgresGraphWorkspaceDialect.Instance)
    {
        _mappings = mappings;
    }

    /// <inheritdoc />
    ConventionSet IConventionSetPlugin.ModifyConventions(
        ConventionSet conventionSet
    )
    {
        base.ModifyConventions(conventionSet);

        if (conventionSet
            .ModelFinalizingConventions
            .OfType<PostgresGraphTimestampModelConvention>()
            .Any())
        {
            return conventionSet;
        }

        var capture = conventionSet.ModelFinalizingConventions.FindIndex(convention =>
            convention is GraphModelCaptureConvention);

        if (capture < 0)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "PostgreSQL timestamp transport requires the graph capture boundary.");
        }

        conventionSet.ModelFinalizingConventions.Insert(capture, new PostgresGraphTimestampModelConvention(_mappings));

        return conventionSet;
    }
}
