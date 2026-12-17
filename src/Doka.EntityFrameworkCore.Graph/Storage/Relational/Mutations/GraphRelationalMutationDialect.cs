namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Supplies native transaction, protection and generated-output facts for the shared writer.</summary>
internal abstract class GraphRelationalMutationDialect
{
    /// <summary>Gets the actual EF provider selected by this dialect.</summary>
    internal abstract string ProviderName { get; }

    /// <summary>Gets whether native rollback releases acquired protection needed for prefix reconciliation.</summary>
    internal abstract bool ProtectionSurvivesSavepointRollback { get; }

    /// <summary>Gets whether native output variables must preserve the observed physical type and collation.</summary>
    internal virtual bool RequiresPhysicalOutputDomain => false;

    /// <summary>Gets whether count SQL returns one scalar count rather than one row per affected original.</summary>
    internal virtual bool HasScalarAffectedCount => false;

    /// <summary>Returns a positive trigger-free catalog proof or declines page-level original writes.</summary>
    internal virtual (string Sql, string Relation)? IndependentEdgeCheck(
        GraphRelationalMutationTable table
    ) => null;

    /// <summary>Qualifies the actual native Host transaction before protection or marker creation.</summary>
    internal abstract Task RequireTransactionAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    );

    /// <summary>Acquires native protection over the declared source's complete graph scope.</summary>
    internal abstract Task ProtectAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    );

    /// <summary>Protects a local operation's lifecycle anchor before per-source admission.</summary>
    /// <remarks>Providers with an already exclusive writer or protected source ranges need no extra anchor.</remarks>
    internal virtual Task ProtectLocalDefinitionAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    ) => Task.CompletedTask;

    /// <summary>Protects a touched physical owner before derived effects or its original write.</summary>
    /// <remarks>Providers whose initial protection already covers every touched row need no extra lock.</remarks>
    internal virtual Task ProtectRowAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationRow row,
        bool deleting,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    // WHY: Projected cells carry the CLR types of their mapped properties.
    /// <summary>Locks every physical owner in a detached read page before its first row can escape.</summary>
    internal virtual Task ProtectReadPageAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Restores native point protection released by rollback before comparing an original image.</summary>
    /// <remarks>Engines retaining initial writer/range protection need no additional native acquisition.</remarks>
    internal virtual ValueTask<bool> ProtectReconciledRowAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        bool expectedPresent,
        CancellationToken cleanupCancellationToken
    ) => ValueTask.FromResult(true);

    /// <summary>Escalates the graph lifecycle boundary before capturing broad native before-images.</summary>
    internal abstract Task ProtectDatabaseImagesAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    );

    /// <summary>Returns one if no trigger and no referential action of the catalog can write a graph table.</summary>
    /// <param name="command">Receives the parameters of the statement.</param>
    /// <param name="tables">The instance, node and edge tables of the graph, the edge table last.</param>
    internal abstract string DerivedWriteCheckSql(
        DbCommand command,
        IReadOnlyList<GraphRelationalMutationTable> tables
    );

    /// <summary>Binds one physical name per table and returns the parameter references in the given order.</summary>
    protected static string[] BindNames(
        DbCommand command,
        IReadOnlyList<GraphRelationalMutationTable> tables,
        Func<GraphRelationalMutationTable, string> name
    )
    {
        var references = new string[tables.Count];

        for (var index = 0; index < references.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "table" + index.ToString(CultureInfo.InvariantCulture);
            parameter.Value = name(tables[index]);
            command.Parameters.Add(parameter);
            references[index] = "@" + parameter.ParameterName;
        }

        return references;
    }

    /// <summary>Renders exact stored-value equality independently of a column's aliasing collation.</summary>
    internal abstract string ExactImageValueSql(
        string first,
        string second
    );

    /// <summary>Gets a writable native snapshot type for an observed physical source value.</summary>
    internal virtual string ImageColumnType(
        GraphNativeValueFacts facts
    ) => facts.ColumnType;

    /// <summary>Creates the actual private marker in the original native transaction.</summary>
    internal abstract string SavepointSql(
        string marker
    );

    /// <summary>Rolls back only the actual private marker.</summary>
    internal abstract string RollbackSql(
        string marker
    );

    /// <summary>Releases the marker, or returns null when the native engine retains nonreleasable markers.</summary>
    internal abstract string? ReleaseSql(
        string marker
    );

    /// <summary>Renders one insertion with actual native typed output; values are already parameterized.</summary>
    internal abstract string InsertReturningSql(
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> slots,
        IReadOnlyList<(string Column, string StoreType)> returning
    );

    /// <summary>Returns the actual affected count independently of session NOCOUNT settings.</summary>
    internal abstract string UpdateCountSql(
        string table,
        string assignments,
        string predicate
    );

    /// <summary>Returns the actual affected count independently of session NOCOUNT settings.</summary>
    internal abstract string DeleteCountSql(
        string table,
        string predicate
    );

    /// <summary>Samples actual activity of the original Host transaction without relying on EF wrappers.</summary>
    internal abstract ValueTask<bool> IsTransactionActiveAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    );
}
