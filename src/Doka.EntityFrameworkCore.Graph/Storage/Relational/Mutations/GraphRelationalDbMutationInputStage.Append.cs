namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationInputStage
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <inheritdoc />
    internal override async Task AppendAsync(
        object?[] values,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_sealed || values.Length != _columns.Count)
        {
            throw Invalid("A typed input append requires its open complete scalar layout.");
        }

        var records = values.Length + 1L;

        if (_direct.Count == MaximumBufferedRows)
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);

            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (Execution.RemainingRetainedRecords is not { } remaining
            || (!_created && remaining >= records + 1))
        {
            Execution.Retain(records);

            try
            {
                var snapshot = new object?[values.Length];

                for (var index = 0; index < snapshot.Length; index++)
                {
                    snapshot[index] = GraphHostProofValueSnapshots.Snapshot(
                        _columns[index].Mapping.Comparer,
                        values[index]);
                }

                _direct.Add(new GraphRelationalMutationInputRow(_count, snapshot));
                _directRetained += records;
            }
            catch
            {
                Execution.Release(records);

                throw;
            }
        }
        else
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);

            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);

            _ = await InsertAsync(values, cancellationToken)
                .ConfigureAwait(false);
        }

        _count = checked(_count + 1);
    }

    /// <summary>
    /// Requires the qualified Host provider and pipeline, then tags the projection for ordinal capture.
    /// </summary>
    private IQueryable QualifiedProjection(
        IQueryable projected,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_sealed
            || _count != 0
            || projected.Provider
            != _lease.Context.GetService<
                IAsyncQueryProvider>())
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Projected input requires the same actual Host query provider and an empty native stage.");
        }

        if (!GraphRelationalInputProjection.IsCarrier(projected.ElementType)
            || _lease.Context.GetService<IQueryCompilationContextFactory>()
                is not GraphRelationalPagingCompilationContextFactory { IsQualified: true })
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Projected input requires the qualified native scalar-projection compilation pipeline.");
        }

        // WHY: EF can deduplicate repeated fields and constants. Its actual shaper, rather than
        // the number of logical cells, determines their native ordinals before INSERT SELECT.
        projected = projected.Provider.CreateQuery(
            Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.TagWith),
                [projected.ElementType],
                projected.Expression,
                Expression.Constant(GraphRelationalInputProjection.Tag)));

        return projected;
    }

    /// <summary>Limits the copy to one row beyond the remaining retained or transition budget.</summary>
    private IQueryable Bounded(
        IQueryable projected
    )
    {
        var maximum = Execution.RemainingRetainedRecords;

        if (Execution.RemainingTransitions is { } work)
        {
            maximum = maximum is { } retained
                ? Math.Min(retained, work)
                : work;
        }

        if (maximum is >= 0 and < int.MaxValue)
        {
            projected = projected.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Take),
                    [projected.ElementType],
                    projected.Expression,
                    Expression.Constant((int)maximum.Value + 1)));
        }

        return projected;
    }

    /// <summary>Moves the prepared native input parameters onto the copy command.</summary>
    private void MoveParameters(
        DbCommand prepared,
        DbCommand command
    )
    {
        if (prepared.CommandType is not CommandType.Text
            || prepared.GetType() != command.GetType()
            || !ReferenceEquals(prepared.Connection, _lease.NativeConnection)
            || !ReferenceEquals(prepared.Transaction, _lease.NativeTransaction))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The projected input did not prepare the original native command and transaction.");
        }

        // WHY: Moving the genuine parameters preserves provider-specific types, converters and facets.
        // Recreating them from DbType or interpolating values would lose the prepared native envelope.
        while (prepared.Parameters.Count != 0)
        {
            var parameter = prepared.Parameters[0];

            if (parameter.Direction is not ParameterDirection.Input)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "A projected input requires ordinary native input parameters.");
            }

            prepared.Parameters.RemoveAt(0);
            command.Parameters.Add(parameter);
        }
    }

    /// <summary>Validates and charges the actual native Int64 count of the completed copy.</summary>
    private long RetainCopiedRows(
        object? actual
    )
    {
        var rows = actual is not null and not DBNull
            ? Convert.ToInt64(actual, CultureInfo.InvariantCulture)
            : throw Invalid("A projected input returned no actual native row count.");

        if (rows < 0)
        {
            throw Invalid("A projected input returned a negative native row count.");
        }

        Execution.Retain(rows);
        _databaseRetained = checked(_databaseRetained + rows);
        _count = rows;

        if (Execution.RemainingTransitions is { } available
            && rows > available)
        {
            throw Execution.CreateBudgetExceededException(GraphBudgetKind.ExaminedTransitions);
        }

        return rows;
    }
}
