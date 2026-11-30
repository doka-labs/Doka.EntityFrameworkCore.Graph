namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Runs private workspace commands under their existing native session and cleanup lifetime.</summary>
internal static class GraphRelationalWorkspaceCommand
{
    /// <summary>Publishes native completion before checking the forward budget again.</summary>
    internal static async ValueTask ExecuteAsync(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    )
    {
        Validate(session, execution, cleanup, cancellationToken);
        var command = Create(session, text, parameters);
        await using var commandDisposal = command.ConfigureAwait(false);
        var count = await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        completed?.Invoke(count);
        Validate(session, execution, cleanup, cancellationToken);
    }

    /// <summary>
    /// Requires one native truth scalar and retains the original failure if reader cleanup also fails.
    /// </summary>
    internal static async ValueTask<bool> TruthAsync(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        Validate(session, execution, false, cancellationToken);
        var command = Create(session, text, parameters);
        await using var commandDisposal = command.ConfigureAwait(false);
        DbDataReader? reader = null;
        Exception? failure = null;
        var result = false;

        try
        {
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (reader.FieldCount != 1
                || !await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native workspace membership proof returned no single truth value.");
            }

            result = reader.GetValue(0) switch
            {
                bool value => value,
                int value and (0 or 1) => value == 1,
                long value and (0L or 1L) => value == 1,
                _ => throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native workspace membership result is outside its exact truth domain."),
            };

            if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await reader
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native workspace membership proof returned an unexpected extra result.");
            }

            Validate(session, execution, false, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    private static DbCommand Create(
        GraphRelationalReadSession session,
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters
    )
    {
        var command = session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        try
        {
            command.Transaction = session.Context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = text;

            if (session.Context.Database.GetCommandTimeout() is { } timeout)
            {
                // WHY: Cleanup and forward commands share the Host's per-command policy.
                // Null retains the driver's native default; zero must remain unlimited.
                command.CommandTimeout = timeout;
            }

            // WHY: Create native command parameters sequentially from the indexed parameter description.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < parameters.Count; index++)
            {
                command.Parameters.Add(
                    parameters[index]
                        .Create(command));
            }

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    private static void Validate(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        if (cleanup)
        {
            session.ValidateCleanup(cancellationToken);
        }
        else
        {
            session.Validate(execution, cancellationToken);
        }
    }

    /// <summary>Selects native Int64 verification only when the affected-row contract can exceed Int32.</summary>
    internal static bool RequiresWideCount(
        long maximumAffected
    ) => maximumAffected > int.MaxValue;

    /// <summary>Keeps the Int32 native fast path and constructs count SQL only for genuinely large changes.</summary>
    internal static ValueTask ExecuteOwnedAsync(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        GraphRelationalWorkspaceDialect dialect,
        ISqlGenerationHelper sql,
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        GraphRelationalWorkspacePopulation population,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    )
    {
        if (!RequiresWideCount(population.MaximumAffected))
        {
            return ExecuteAsync(
                session,
                execution,
                text,
                parameters,
                completed,
                cancellationToken,
                cleanup);
        }

        var owned = $$"""
            (SELECT 1 AS {{sql.DelimitIdentifier("Witness")}} FROM {{population.Address}} WHERE {{
                population.Predicate
            }}) AS {{sql.DelimitIdentifier("dgp_owned_count")}}
            """;

        var cardinality = new GraphRelationalWorkspaceCardinality(
            dialect.CountInputSql(owned),
            population.MaximumAffected,
            population.ExpectedBefore,
            population.Appends);

        return ExecuteCountedAsync(
            session,
            execution,
            text,
            parameters,
            cardinality,
            completed,
            cancellationToken,
            cleanup);
    }

    /// <summary>
    /// Proves a large owned-population change through native completion and Int64 counts, without RecordsAffected.
    /// </summary>
    internal static async ValueTask ExecuteCountedAsync(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        GraphRelationalWorkspaceCardinality cardinality,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    )
    {
        var before = await CountAsync(session, execution, cardinality.CountSql, parameters, cleanup, cancellationToken)
            .ConfigureAwait(false);

        cardinality.RequireBefore(before);
        Validate(session, execution, cleanup, cancellationToken);
        var command = Create(session, text, parameters);
        await using var commandDisposal = command.ConfigureAwait(false);
        DbDataReader? reader = null;
        Exception? failure = null;
        var completionCancellationToken = cleanup
            ? cancellationToken
            : CancellationToken.None;

        try
        {
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: A returned reader acknowledges dispatch. Reconcile its actual effect
            // independently of forward cancellation; native commands retain the Host timeout.
            if (reader.FieldCount != 0
                || await reader
                    .ReadAsync(completionCancellationToken)
                    .ConfigureAwait(false)
                || await reader
                    .NextResultAsync(completionCancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native workspace change returned an unexpected data result.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        var after = await CountAsync(
                session,
                execution,
                cardinality.CountSql,
                parameters,
                cleanup: true,
                cancellationToken: completionCancellationToken)
            .ConfigureAwait(false);

        var changed = cardinality.Changed(before, after);
        completed?.Invoke(changed);
        Validate(session, execution, cleanup, cancellationToken);
    }

    private static async ValueTask<long> CountAsync(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        Validate(session, execution, cleanup, cancellationToken);
        var command = Create(session, text, parameters);
        await using var commandDisposal = command.ConfigureAwait(false);
        DbDataReader? reader = null;
        Exception? failure = null;
        long count = 0;

        try
        {
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not
            // block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            if (reader.FieldCount != 1
                || !await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.IsDBNull(0))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native workspace count returned no exact Int64 cardinality.");
            }

            count = reader.GetInt64(0);

            if (count < 0
                || await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await reader
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native workspace count returned an invalid cardinality result.");
            }

            Validate(session, execution, cleanup, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return count;
    }
}

/// <summary>Defines one actual owned population whose native cardinality proves an append or complete drain.</summary>
internal readonly record struct GraphRelationalWorkspaceCardinality(
    string CountSql,
    long MaximumAffected,
    long? ExpectedBefore,
    bool Appends
)
{
    /// <summary>Checks tracked population evidence before any large native mutation is dispatched.</summary>
    internal void RequireBefore(
        long actual
    )
    {
        if (MaximumAffected < 0
            || actual < 0
            || (!Appends && actual > MaximumAffected)
            || (ExpectedBefore is { } expected && actual != expected))
        {
            throw ChangedPopulation();
        }
    }

    /// <summary>Retains full Int64 differences and rejects partial drains, reversals or impossible counts.</summary>
    internal long Changed(
        long before,
        long after
    )
    {
        RequireBefore(before);

        if (after < 0
            || (Appends && after < before)
            || (!Appends && after != 0))
        {
            throw ChangedPopulation();
        }

        var changed = Appends
            ? after - before
            : before;

        if (changed > MaximumAffected)
        {
            throw ChangedPopulation();
        }

        return changed;
    }

    private static GraphQueryException ChangedPopulation() => new(
        GraphQueryFailureReason.SessionChanged,
        "The actual native workspace cardinality differs from its owned mutation contract.");
}

/// <summary>Identifies the exact existing owned population changed by one append or complete drain.</summary>
internal readonly record struct GraphRelationalWorkspacePopulation(
    string Address,
    string Predicate,
    long MaximumAffected,
    long? ExpectedBefore,
    bool Appends
);

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains the existing native mapping responsible for a workspace command parameter.</summary>
internal sealed record GraphRelationalWorkspaceParameter(
    string Name,
    RelationalTypeMapping Mapping,
    object? Value,
    bool Nullable
)
{
    internal DbParameter Create(
        DbCommand command
    ) => Mapping.CreateParameter(command, $$"""@{{Name}}""", Value, Nullable);
}
