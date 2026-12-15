namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNativeProtectionRead
{
    /// <summary>Builds a locking read from an actual qualified table, complete predicates and mapped columns.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty>? projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string? forcedIndex,
        MySqlGraphWriterLock locking,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null,
        Comparison? comparison = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var statement = BuildRead(
                scope,
                table,
                projection,
                values,
                forcedIndex,
                locking,
                alternativeValues,
                comparison);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Appends one native mapped equality result for every finite declared comparison.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenComparedAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty>? projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string? forcedIndex,
        MySqlGraphWriterLock locking,
        IReadOnlyList<Comparison> comparisons,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var statement = BuildRead(
                scope,
                table,
                projection,
                values,
                forcedIndex,
                locking,
                alternativeValues,
                null,
                comparisons: comparisons);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Owns native guard preparation and the full locking range under the same actual producer.</summary>
    internal static ValueTask<(MySqlGraphNativeProtectionRead Read, string Index)> OpenRangeAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null
    ) => OpenRangeAsync(scope, table, values, MySqlGraphWriterLock.Update, cancellationToken, alternativeValues);

    /// <summary>Retains the native prefix while acquiring the existing shared or update-lock projection.</summary>
    internal static async ValueTask<(MySqlGraphNativeProtectionRead Read, string Index)> OpenRangeAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        MySqlGraphWriterLock locking,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null,
        IReadOnlyList<Comparison>? comparisons = null,
        bool scopeOnly = false,
        MySqlGraphJournalLease? journal = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var selected = Snapshot(values);
            var alternative = alternativeValues is null
                ? null
                : Snapshot(alternativeValues);

            var prefix = MySqlGraphNativeIndexQualification.GuardPrefix(
                table,
                selected.Keys.ToArray(),
                alternative?.Keys.ToArray());

            var facts = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var projection = locking is MySqlGraphWriterLock.Share
                ? table.Properties
                : null;

            var unmeteredScope = scopeOnly
                && IsUnmeteredScope(scope, facts, locking, alternative is null && comparisons is null);

            if (unmeteredScope && journal is not null)
            {
                journal.Validate(scope);
                read._journal = journal;
            }

            // WHY: Admission checked InnoDB and the complete scope-first primary key under
            // metadata locks. The closed read still verifies both the table and every index
            // component before publishing its locator. No other read borrows this proof.
            var index = JournalPrimaryIndex(read, table, prefix)
                ?? await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(scope, table, prefix, read, cancellationToken)
                    .ConfigureAwait(false);

            read._accessPrefix = prefix;
            read._accessIndex = index;
            read._countedRange = unmeteredScope && journal is null;
            var statement = BuildRead(
                scope,
                table,
                projection,
                selected,
                index,
                locking,
                alternative,
                null,
                read,
                comparisons,
                ForceQualifiedIndex(facts));

            try
            {
                await read
                    .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException native) when (locking is MySqlGraphWriterLock.Share
                && native.ErrorCode is MySqlErrorCode.BadFieldError)
            {
                // WHY: Only this generated mapped-source dispatch owns the missing-column failure.
                // It cannot establish a locator or marker; the outer abort preserves independent cleanup.
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The mapped physical source projection no longer matches its installed columns.",
                    native);
            }

            return (read, index);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    // WHY: A scope barrier consumes no original values. Metered or observed scans must
    // still charge each record. Only a separate instance barrier can replace the full scan.
    private static bool IsUnmeteredScope(
        MySqlGraphMutationScope scope,
        MySqlGraphRuntimeFacts facts,
        MySqlGraphWriterLock locking,
        bool singleRange
    ) => (facts.IsMariaDb || scope.Journal is not null)
        && locking is MySqlGraphWriterLock.Update
        && singleRange
        && scope.Execution is
        {
            HasElapsedTimeLimit: false, RemainingTransitions: null, RemainingRetainedRecords: null,
            Observations: null,
        };

    /// <summary>Selects the primary key that admission already proved for a journal-owned range.</summary>
    /// <returns><c>PRIMARY</c>, or <see langword="null" /> when the index must be qualified natively.</returns>
    private static string? JournalPrimaryIndex(
        MySqlGraphNativeProtectionRead read,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix
    ) => read._journal is not null
        && prefix is [var coordinate]
        && table.Metadata.FindPrimaryKey()
            ?.Properties is [var first, ..]
        && ReferenceEquals(first, coordinate)
            ? "PRIMARY"
            : null;

    /// <summary>Touches the actual table for locator metadata only after genuine native protection.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenLocatorMetadataAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        scope.Validate(cancellationToken);

        if (!scope.Boundary.HasQualifiedRollbackMarker)
        {
            throw Invariant("Locator metadata requires this frame's already qualified rollback marker.");
        }

        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var index = scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier("PRIMARY");

            var sql = $$"""
                SELECT 1 FROM {{table.Address}} FORCE INDEX ({{index}}) WHERE 1 = 0 LOCK IN SHARE MODE
                """;

            return await read
                .DispatchAsync(sql, Array.Empty<MySqlGraphParameter>(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Replays an acquired native prefix while opening one bounded actual-table page.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenPageAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        Prefix prefix,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        int maximum,
        CancellationToken cancellationToken,
        IReadOnlyList<Comparison>? comparisons = null,
        MySqlGraphPhysicalSource.Page? upper = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            ValidatePage(table, projection, locator, maximum);
            List<MySqlGraphParameter> parameters = [];
            var predicate = prefix.Match(scope, table, parameters, "p");

            if (upper is not null
                && !ReferenceEquals(prefix, upper.Range.RequirePrefix(scope, table.Metadata)))
            {
                throw Invariant("The native upper locator belongs to another acquired physical prefix.");
            }

            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var statement = BuildPageSql(
                scope,
                table,
                projection,
                predicate,
                parameters,
                forcedIndex,
                locator,
                after,
                maximum,
                comparisons,
                upper,
                forceIndex);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken, sorted: true)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Observes one fresh native maximum without opening a forward suffix beyond its scope.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenMaximumAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        Prefix prefix,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        CancellationToken cancellationToken
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            ValidatePage(table, locator, locator, 1);
            List<MySqlGraphParameter> parameters = [];
            var predicate = prefix.Match(scope, table, parameters, "p");
            var index = scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(forcedIndex);

            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var maximum = MySqlGraphWriterSourceQuery
                .SelectSql(table, locator, [], parameters, index, forceIndex: forceIndex)
                .Append(" WHERE (")
                .Append(predicate)
                .Append(") ORDER BY ")
                .AppendJoin(", ", locator.Select(property => $$"""{{table.LocatorColumn(property, "p")}} DESC"""))
                .Append(" LIMIT 1 FOR UPDATE");

            var advance = after is null
                ? "TRUE"
                : MySqlGraphWriterSourceQuery.AfterSql(
                    locator,
                    after,
                    property => table.LocatorColumn(property, "maximum"),
                    parameters);

            var sql = $$"""
                SELECT `maximum`.*, (CASE WHEN {{advance}} THEN TRUE ELSE FALSE END) AS __doka_advance
                 FROM ({{maximum}}) AS `maximum`
                """;

            return await read
                .DispatchAsync(sql, parameters, cancellationToken, sorted: true)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Selects the observed engine's hint policy for qualified ranges and acquired physical pages.</summary>
    private static async ValueTask<bool> ForceQualifiedIndexAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    )
    {
        var facts = await scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        return ForceQualifiedIndex(facts);
    }

    private static bool ForceQualifiedIndex(
        MySqlGraphRuntimeFacts facts
    )
    {
        // WHY: MySQL FORCE INDEX can skip multi-range costing and choose a full index scan,
        // retaining foreign next-key locks. USE preserves the qualified index allowlist without
        // that FORCE-only shortcut. Native draining and catalog proof remain the protection authority;
        // neither hint guarantees a universal access plan. MariaDB retains its qualified FORCE route.
        return facts.IsMariaDb;
    }
}
