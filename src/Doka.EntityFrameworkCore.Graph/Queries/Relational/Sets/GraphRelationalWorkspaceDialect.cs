namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies only native temporary-workspace syntax and physical coordinate collation.</summary>
internal abstract class GraphRelationalWorkspaceDialect
{
    /// <summary>Gets whether ordinary TEXT keys round trip under the native column comparison.</summary>
    internal virtual bool SupportsTextSeeks => false;

    /// <summary>Gets whether duplicate-eliminating recursive unions complete without a native depth cap.</summary>
    internal virtual bool SupportsRecursiveClosure => false;

    /// <summary>Gets whether a recursive term can correlate a subquery instead of using several terms.</summary>
    internal virtual bool SupportsLateralJoin => false;

    /// <summary>Gets whether borrowed pairs need ordered joins and a statement-local materialization fence.</summary>
    internal virtual bool MaterializeBorrowedPairs => false;

    /// <summary>Gets whether successful rollback undoes temporary objects created inside that actual marker.</summary>
    internal abstract bool CreationRollsBackWithSavepoint { get; }

    /// <summary>Gets whether this native platform qualifies an optional copied final result basis.</summary>
    internal virtual bool SupportsCopiedResultBasis => false;

    /// <summary>Restricts copy-derived order to numeric domains when native CTAS loses text collation.</summary>
    internal virtual bool CopiedResultBasisNumericOrderOnly => false;

    /// <summary>Gets whether scalar order expressions need their actual native column collation restored.</summary>
    internal virtual bool RequiresScalarOrderCollation => false;

    /// <summary>Gets native ascending NULL placement for relation ordering and matching seek boundaries.</summary>
    internal virtual bool AscendingNullsFirst => true;

    /// <summary>Preserves null equality for optional components of the private result layout.</summary>
    internal virtual string MatchResult(
        string left,
        string right
    ) => $$"""({{left}} = {{right}} OR ({{left}} IS NULL AND {{right}} IS NULL))""";

    /// <summary>Reads a bounded typed input page after its exact native insertion ordinal.</summary>
    internal abstract string ReadInputPageSql(
        string table,
        string columns,
        string ordinal,
        string afterParameter,
        string takeParameter
    );

    /// <summary>Declares the private native insertion ordinal whose value is returned with each staged row.</summary>
    internal abstract string InputOrdinalSql(
        string ordinal,
        string storeType
    );

    /// <summary>Counts actual native input rows using a result type that supports Int64 cardinalities.</summary>
    internal abstract string CountInputSql(
        string table
    );

    /// <summary>Names a connection-local table without changing the Host's permanent namespace.</summary>
    internal abstract string TemporaryName(
        string suffix
    );

    /// <summary>Creates one owned native temporary table from already qualified column declarations.</summary>
    internal abstract string CreateTemporaryTableSql(
        string quotedName,
        string columns
    );

    /// <summary>Drops precisely the temporary object whose creation succeeded for this owner.</summary>
    internal abstract string DropTemporaryTableSql(
        string quotedName
    );

    /// <summary>Copies the empty native projection schema without evaluating any result row.</summary>
    internal virtual string CreateCopiedResultBasisSql(
        string quotedName,
        string emptySelect
    ) => throw new InvalidOperationException("The native provider has no qualified copied result basis.");

    /// <summary>Qualifies a complete lookup tuple without narrowing any copied native value domain.</summary>
    internal virtual bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates
    ) => false;

    /// <summary>Checks the actual held native session's complete lookup capacity before writing any rows.</summary>
    internal virtual bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates,
        GraphRelationalReadSession session
    ) => CanIndexLookup(coordinates);

    /// <summary>Requires the exact installed private lookup inventory from the actual native catalog.</summary>
    internal virtual Task RequireLookupIndexesAsync(
        GraphRelationalReadSession session,
        IEntityType row,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    /// <summary>Declares an inline nonunique lookup or returns null for separate creation.</summary>
    internal virtual string? InlineLookupIndexSql(
        string quotedIndex,
        string quotedColumns
    ) => null;

    /// <summary>Creates one nonunique native lookup only after its owned temporary table exists.</summary>
    internal virtual string CreateLookupIndexSql(
        string quotedTable,
        string quotedIndex,
        string quotedColumns
    ) => $$"""CREATE INDEX {{quotedIndex}} ON {{quotedTable}} ({{quotedColumns}})""";

    /// <summary>Preserves a coordinate's native collation rather than applying a managed approximation.</summary>
    internal abstract string CollationSql(
        GraphNativeValueFacts value,
        ISqlGenerationHelper sql
    );

    /// <summary>Gets the qualified command parameter capacity of the actual held native session.</summary>
    internal abstract int MaximumParameters(
        GraphRelationalReadSession session
    );

    /// <summary>Gets whether the actual configured EF compilation pipeline supports native Int64 offsets.</summary>
    internal abstract bool SupportsLongOffsets(
        DbContext context
    );
}
