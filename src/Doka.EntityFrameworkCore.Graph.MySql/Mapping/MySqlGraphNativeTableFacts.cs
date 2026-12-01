namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Checks native table facts under retained metadata protection and the Host mapping contract.</summary>
internal static partial class MySqlGraphNativeTableFacts
{
    /// <summary>Requires fresh actual InnoDB table facts after real protection reading and before its marker.</summary>
    internal static Task RequireProtectedInnoDbTableAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        scope.Validate(cancellationToken);

        if (!ReferenceEquals(table.Metadata.Model, scope.Lease.Context.Model))
        {
            throw Unqualified("The protected table belongs to another actual mapped model.");
        }

        return scope
            .GetNativeTableFactsCache()
            .RequireInnoDbAsync(table, cancellationToken);
    }

    /// <summary>Checks actual object kind after the finite observer has acquired its retained metadata guard.</summary>
    internal static Task RequirePermanentTableAsync(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        CancellationToken cancellationToken
    ) => owner.Scope is { } scope
        ? scope
            .GetNativeTableFactsCache()
            .RequirePermanentAsync(owner, table, cancellationToken)
        : RequirePermanentCoreAsync(owner, table, cancellationToken);

    private static async Task RequirePermanentCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);
        owner.RequireTransaction();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RequireCatalogProfile(facts);
        var actual = await ReadCatalogAsync(owner, table, facts, cancellationToken)
            .ConfigureAwait(false);

        RequirePermanent(actual);
    }

    private static void RequirePermanent(
        Observation actual
    )
    {
        if ((actual.HasTemporaryStatusColumn
                ? actual.Temporary is not "N"
                : actual.Temporary is not null)
            || actual.Kind is not ("BASE TABLE" or "SYSTEM VERSIONED"))
        {
            throw Unsupported("The native catalog does not match the required permanent base-table mapping.");
        }
    }

    private static void RequireCatalogProfile(
        MySqlGraphRuntimeFacts facts
    )
    {
        // WHY: Native feature minima are shared with other readers; the test-image matrix
        // does not decide whether a later server can expose its actual catalog facts.
        if (!facts.Capabilities.HasSupportedBaseline)
        {
            throw Unqualified("Actual table-kind observation is not qualified for this native server profile.");
        }
    }

    private static async ValueTask<Observation> ReadCatalogAsync(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        MySqlGraphRuntimeFacts facts,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);
        owner.RequireTransaction();

        var parameters = CatalogParameters(owner, table, facts);

        Observation? actual = null;
        var count = 0;
        var nonbase = false;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            // WHY: Filtering BASE TABLE or TEMPORARY first would hide a session shadow and
            // incorrectly certify its permanent namesake. Every matching catalog row is observed.
            // WHY: MySQL's catalog has no temporary-table inventory. NULL records that absent
            // capability explicitly; the Host physical-mapping prerequisite supplies shadow exclusion.
            // It is not a fabricated observation that the resolved object is permanent. See D-046.
            var temporary = facts.Capabilities.HasTemporaryStatusColumn
                ? "TEMPORARY"
                : "NULL AS TEMPORARY";

            var dispatched = await owner
                .ReadAsync(
                    $$"""
                    SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, {{temporary}}, ENGINE
                     FROM information_schema.TABLES WHERE TABLE_SCHEMA = COALESCE(@schema, DATABASE()) AND
                     TABLE_NAME = @table
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (data.FieldCount != 5)
            {
                throw Unqualified("The actual table catalog returned an unexpected result shape.");
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);
                var observed = CatalogRow(data, facts, count == 0, out var rowNonbase);
                nonbase |= rowNonbase;

                if (count < 2)
                {
                    count++;
                }

                actual ??= observed;
            }

            if (nonbase)
            {
                throw Unsupported("A same-address temporary or nonbase object prevents native table proof.");
            }

            if (count != 1
                || actual is null
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unqualified("The actual native table is missing or has ambiguous same-address objects.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);

        return actual ?? throw Unqualified("The actual native table was not observed.");
    }

    /// <summary>Resolves the mapped table and binds its schema and name for the catalog read.</summary>
    private static MySqlGraphParameter[] CatalogParameters(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        MySqlGraphRuntimeFacts facts
    )
    {
        var relational = owner.Context.Model.GetRelationalModel();
        var mapped = relational.FindTable(table.Name, table.Schema);

        if (mapped is null
            && (table.Schema is null
                || StringComparer.Ordinal.Equals(table.Schema, facts.Database)))
        {
            mapped = relational.FindTable(table.Name, null);
        }

        if (mapped is null)
        {
            throw Unqualified("Native table qualification requires the actual closed mapped table.");
        }

        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unqualified("Native table qualification requires its existing text mapping.");

        return
        [
            new MySqlGraphParameter("schema", mapping, table.Schema, true),
            new MySqlGraphParameter("table", mapping, table.Name, false),
        ];
    }

    /// <summary>Classifies one catalog row; observes it only when it is the first row.</summary>
    private static Observation? CatalogRow(
        MySqlDataReader data,
        MySqlGraphRuntimeFacts facts,
        bool first,
        out bool nonbase
    )
    {
        var schema = data.GetString(0);
        var name = data.GetString(1);
        var kind = data.GetString(2);

        // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
        // not block; the async overload would only add a state machine per cell.
        // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
        var temporaryStatus = data.IsDBNull(3)
            ? null
            : data.GetString(3);

        var engine = data.IsDBNull(4)
            ? null
            : data.GetString(4);

        nonbase = (facts.Capabilities.HasTemporaryStatusColumn
                ? temporaryStatus is not "N"
                : temporaryStatus is not null)
            || kind is not ("BASE TABLE" or "SYSTEM VERSIONED");

        return !first
            ? null
            : new Observation(
                StoreObjectIdentifier.Table(name, schema),
                kind,
                temporaryStatus,
                facts.Capabilities.HasTemporaryStatusColumn,
                engine);
    }

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record Observation(
        StoreObjectIdentifier Address,
        string Kind,
        string? Temporary,
        bool HasTemporaryStatusColumn,
        string? Engine
    );
}
