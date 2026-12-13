namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies MySQL-family model metadata while leaving graph rules in the shared compiler.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class MySqlGraphModelPolicy : IGraphProviderModelPolicy, IGraphChangeJournalPolicy
{
    private readonly ISqlGenerationHelper _sql;
    private readonly IRelationalTypeMappingSource _typeMappings;

    private readonly ICurrentDbContext? _current;

    /// <summary>Obtains the configured server family without opening a connection during model building.</summary>
    public MySqlGraphModelPolicy(
        IRelationalTypeMappingSource typeMappings,
        ISqlGenerationHelper sql,
        ICurrentDbContext current
    ) : this(typeMappings, sql)
    {
        _current = current;
    }

    internal MySqlGraphModelPolicy(
        IRelationalTypeMappingSource typeMappings,
        ISqlGenerationHelper sql
    )
    {
        _typeMappings = typeMappings;
        _sql = sql;
    }

    public string ProviderName => "Doka.EntityFrameworkCore.MySql";

    /// <inheritdoc />
    public bool CanCreateOptionalIndex(
        IReadOnlyList<IConventionProperty> properties
    ) => MySqlGraphResultLookupLayout.ModelEligible(properties, _typeMappings);

    public bool IsServerIdentity(
        IConventionProperty property
    )
    {
        // WHY: Doka 10.6.3 exposes the strategy enum publicly, but its property accessor is internal.
        // Keep the pinned annotation bridge here; ValueGenerated also describes client-only generators.
        var value = property.FindAnnotation("Doka:MySql:ValueGenerationStrategy")
            ?.Value;

        if (value is null)
        {
            return false;
        }

        if (value is not MySqlValueGenerationStrategy strategy
            || !Enum.IsDefined(strategy))
        {
            throw Unsupported("The selected native value-generation strategy is not a qualified typed value.");
        }

        return strategy is MySqlValueGenerationStrategy.AutoIncrement;
    }

    public string SqlLiteral(
        RelationalTypeMapping mapping,
        object? value
    ) => mapping.GenerateSqlLiteral(value);

    // WHY: "When you insert any other value into an AUTO_INCREMENT column, the column is set to that value".
    // https://dev.mysql.com/doc/refman/8.4/en/example-auto-increment.html
    public bool RejectsSuppliedIdentity(
        IConventionProperty property
    ) => false;

    public void AddFinalizingConvention(
        ConventionSet conventions,
        IModelFinalizingConvention convention
    )
    {
        var index = MySqlGraphConventionOrder.IndexBudgetBoundary(conventions);

        if (index < 0)
        {
            throw Unsupported("The selected native provider does not expose the qualified index-budget lifecycle.");
        }

        // WHY: The native class is internal. Its pinned identity locates the ordering boundary without replacing it.
        conventions.ModelFinalizingConventions.Insert(index, convention);
    }

    private static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);
}
