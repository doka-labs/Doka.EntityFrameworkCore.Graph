namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCompactReferences
{
    private static async ValueTask<ulong> NodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        bool requireExisting,
        CancellationToken cancellationToken
    )
    {
        var bound = await BindNodeAsync(protection, generation, source, root, row, cancellationToken)
            .ConfigureAwait(false);

        return await ResolveAsync(
                protection,
                bound.Table,
                bound.Identity,
                bound.Witness,
                "Node",
                requireExisting,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static ValueTask<ulong> ResolveAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> identity,
        Dictionary<IProperty, object?> witness,
        string generated,
        bool requireExisting,
        CancellationToken cancellationToken
    ) => GraphAdjacencyMaintenance.ResolveCompactAsync(
        new NativeCompactRows(protection, table, identity, witness, generated),
        !requireExisting,
        cancellationToken);

    private static async ValueTask<ulong?> FindCurrentAsync(
        MySqlGraphWriteProtection protection,
        MapAddress address,
        MySqlException? duplicate,
        CancellationToken cancellationToken
    )
    {
        var frame = protection.Frame;
        var boundary = frame.Boundary;
        var cleanupBefore = boundary.CleanupFailures.Count;
        MySqlGraphRows<ulong>? rows = null;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        Exception? failure = duplicate;
        ulong? result = null;

        try
        {
            processing = frame.BeginNativeScalarObservation(cancellationToken);
            protection.Validate();
            address.RequireCurrent();
            var query = address.CurrentQuery();
            address.RequireCurrent();

            // WHY: Cardinality validation must retain its full two-row observation, rather than
            // silently shortening the duplicate check when only one result would fit the budget.
            if (frame.Execution.RemainingRetainedRecords is < 3)
            {
                throw frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            rows = await MySqlGraphRows<ulong>
                .ReadDependencyAsync(
                    query,
                    frame.Execution,
                    2,
                    address.CurrentInputs.Dependency,
                    processing.Value,
                    cancellationToken)
                .ConfigureAwait(false);

            address.RequireCurrent();
            processing.Value.RequireScalarCurrent(frame, cancellationToken);

            if (rows is { Count: > 1 })
            {
                throw Invariant("A complete current original returned multiple native compact mappings.");
            }

            if (rows is { Count: 1 })
            {
                frame.Execution.AcquireTransition();
                result = rows[0];

                if (result == 0)
                {
                    throw Invariant("An actual generated compact identity must be positive.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, failure, primary);
        }

        failure = FinishCurrent(
            protection,
            address,
            rows,
            processing,
            duplicate,
            result,
            cleanupBefore,
            failure);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    /// <summary>Releases the lookup, rechecks its address and accepts only a duplicate proved by one mapping.</summary>
    private static Exception? FinishCurrent(
        MySqlGraphWriteProtection protection,
        MapAddress address,
        MySqlGraphRows<ulong>? rows,
        MySqlGraphMutationScope.NativeObservation? processing,
        MySqlException? duplicate,
        ulong? result,
        int cleanupBefore,
        Exception? failure
    )
    {
        var frame = protection.Frame;
        var boundary = frame.Boundary;
        var cleanup = GraphReadCleanup.Capture(rows, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
        }

        if (processing is { } observation)
        {
            try
            {
                address.RequireCurrent();
                observation.RequireScalarCurrent(frame, CancellationToken.None);
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, secondary);
            }

            try
            {
                observation.Dispose();
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, secondary);
            }
        }

        failure = AcceptBenignDuplicate(protection, duplicate, result, cleanupBefore, failure);

        return failure;
    }

    private static async ValueTask<ulong?> FindAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> identity,
        Dictionary<IProperty, object?> witness,
        string generated,
        MySqlException? duplicate,
        CancellationToken cancellationToken
    )
    {
        var boundary = protection.Frame.Boundary;
        var execution = protection.Frame.Execution;
        var cleanupBefore = boundary.CleanupFailures.Count;
        RelationalDataReader? reader = null;
        Exception? failure = duplicate;
        ulong? result = null;
        var reserved = false;

        try
        {
            protection.Validate();
            var parameters = new List<MySqlGraphParameter>(identity.Count + witness.Count);
            var predicate = $$"""
                {{table.Match(identity, parameters)}} AND {{table.Match(witness, parameters)}}
                """;

            var sql = $$"""
                SELECT {{table.Column(table.Property(generated))}} FROM {{table.Address}} WHERE {{predicate}}
                 LOCK IN SHARE MODE
                """;

            execution.Retain(1);
            reserved = true;
            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                execution.AcquireTransition();

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                var actual = reader.DbDataReader.GetFieldValue<ulong>(0);

                if (actual == 0)
                {
                    throw Invariant("An actual generated compact identity must be positive.");
                }

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    execution.AcquireTransition();

                    throw Invariant("A complete compact identity returned multiple native mappings.");
                }

                result = actual;
            }
        }
        catch (Exception primary)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, failure, primary);
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(boundary, reader, failure)
            .ConfigureAwait(false);

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(boundary, execution, 1, failure);
        }

        failure = AcceptBenignDuplicate(protection, duplicate, result, cleanupBefore, failure);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    /// <summary>Validates the protection and clears a pending duplicate only after a clean positive lookup.</summary>
    private static Exception? AcceptBenignDuplicate(
        MySqlGraphWriteProtection protection,
        MySqlException? duplicate,
        ulong? result,
        int cleanupBefore,
        Exception? failure
    )
    {
        var boundary = protection.Frame.Boundary;

        if (failure is null
            || (duplicate is not null
                && ReferenceEquals(failure, duplicate)
                && result is not null
                && boundary.CleanupFailures.Count == cleanupBefore))
        {
            try
            {
                protection.Validate();
            }
            catch (Exception validation)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, validation);
            }
        }

        // WHY: A pending native1062 is benign only after full positive correlation, complete
        // validation and clean reader/accounting release. No failure is wrapped or published early.
        if (duplicate is not null
            && result is not null
            && ReferenceEquals(failure, duplicate)
            && boundary.CleanupFailures.Count == cleanupBefore)
        {
            failure = null;
        }

        return failure;
    }

    /// <summary>Admits compiler-equivalent direct bindings without comparing runtime public key values.</summary>
    private static bool SameDeclaredKey(
        GraphKeyDescriptor first,
        GraphKeyDescriptor second,
        StoreObjectIdentifier table
    )
    {
        if (first.CanonicalType != second.CanonicalType
            || first.BindingKind != second.BindingKind
            || first.Components.Count != second.Components.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Components.Count; index++)
        {
            var left = first.Components[index];
            var right = second.Components[index];

            if (!left.Path.SequenceEqual(right.Path)
                || left.ClrType != right.ClrType
                || !Equals(left.Literal, right.Literal)
                || left.Property?.Metadata.GetColumnName(table) != right.Property?.Metadata.GetColumnName(table))
            {
                return false;
            }
        }

        return true;
    }
}
