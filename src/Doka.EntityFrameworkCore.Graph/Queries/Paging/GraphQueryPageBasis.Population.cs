namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphQueryPageBasis<TResult>
{
    private ValueTask<bool> PopulateAsync(
        DbCommand prepared,
        CancellationToken cancellationToken
    )
    {
        _platform.Validate(cancellationToken);

        return GraphResultBasisCommand.RunAsync(
            _platform.Command(string.Empty),
            (command, operationCancellationToken) =>
                PopulateCommandAsync(command, prepared, operationCancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Requires the original native command shape, then moves its input parameters onto the basis command.
    /// </summary>
    private static void AdoptParameters(
        DbCommand command,
        DbCommand prepared
    )
    {
        if (prepared.CommandType is not CommandType.Text
            || prepared.GetType() != command.GetType()
            || !ReferenceEquals(prepared.Connection, command.Connection)
            || !ReferenceEquals(prepared.Transaction, command.Transaction))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The result basis requires the original native command and transaction.");
        }

        while (prepared.Parameters.Count != 0)
        {
            var parameter = prepared.Parameters[0];

            if (parameter.Direction is not ParameterDirection.Input)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The result basis requires native input parameters.");
            }

            prepared.Parameters.RemoveAt(0);
            command.Parameters.Add(parameter);
        }
    }

    // WHY: ExecuteScalarAsync returns the provider's native count as object.
    private void AcceptCount(
        object? actual,
        long? copiedRows
    )
    {
        Count = actual is not null and not DBNull
            ? Convert.ToInt64(actual, CultureInfo.InvariantCulture)
            : throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The composed result basis returned no exact native cardinality.");

        if (copiedRows is { } expected
            && Count != expected)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native result basis did not preserve the exact snapshot-row cardinality.");
        }

        if (_copyDirect)
        {
            _platform.Execution.Retain(Count);
            _retained = checked(_retained + Count);
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async ValueTask<bool> PopulateCommandAsync(
        DbCommand command,
        DbCommand prepared,
        CancellationToken cancellationToken
    )
    {
        AdoptParameters(command, prepared);

        var empty = EmptySql(prepared.CommandText);

        command.CommandTimeout = prepared.CommandTimeout;
        command.CommandText = empty;
        var sourceSchema = await GraphResultBasisCommand
            .EmptySchemaAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (!_copyDirect
            && !GraphResultBasisQualification.TransportDomains(_layout, sourceSchema))
        {
            return false;
        }

        _platform.Validate(cancellationToken);
        var indexFields = _platform.RequestIndex
            ? GraphResultBasisOrderIndex.Qualify(_layout, _order, sourceSchema, _platform.CanIndex, Column)
            : [];

        command.CommandText = indexFields.Count != 0 && _platform.CreateIndexed is { } inline
            ? inline(_address, empty, indexFields)
            : _platform.Create(_address, empty);

        _uncertain = true;
        await CompleteAsync(command, cancellationToken)
            .ConfigureAwait(false);

        _created = true;
        _uncertain = false;
        _platform.Validate(cancellationToken);
        var copiedSchema = await GraphResultBasisCommand
            .RunAsync(
                _platform.Command(
                    $$"""
                    SELECT
                    {{ColumnList()}}
                    FROM {{_address}}
                    WHERE 1 = 0
                    """),
                GraphResultBasisCommand.EmptySchemaAsync,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: CTAS can change physical scalar facets. Decline before copying any source value.
        if (!GraphQueryPageBasisSchema.Same(sourceSchema, copiedSchema, _platform.NumericOrderOnly))
        {
            return false;
        }

        if (indexFields.Count != 0)
        {
            if (_platform.CreateIndexed is null
                && _platform.CreateOrderIndex is { } createIndex)
            {
                _ = await GraphResultBasisCommand
                    .RunAsync(
                        _platform.Command(createIndex(_address, indexFields)),
                        async (index, operationCancellationToken) =>
                        {
                            await CompleteAsync(index, operationCancellationToken)
                                .ConfigureAwait(false);

                            return true;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            HasOrderIndex = _platform.CreateIndexed is not null || _platform.CreateOrderIndex is not null;
        }

        _platform.Validate(cancellationToken);

        long? copiedRows = null;

        if (_copyDirect)
        {
            // WHY: The original finalized projections are inserted physically once. Repeating them
            // in a derived SELECT could let an optimizer evaluate volatile native functions again.
            command.CommandText = DirectCopySql(prepared.CommandText);

            await CompleteAsync(command, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            copiedRows = await CopySnapshotRowsAsync(command, prepared.CommandText, cancellationToken)
                .ConfigureAwait(false);
        }

        _platform.Validate(cancellationToken);
        var actual = await GraphResultBasisCommand
            .RunAsync(
                _platform.Command(_platform.Count(_address)),
                async (count, operationCancellationToken) => await count
                    .ExecuteScalarAsync(operationCancellationToken)
                    .ConfigureAwait(false),
                cancellationToken)
            .ConfigureAwait(false);

        AcceptCount(actual, copiedRows);
        _platform.Validate(cancellationToken);

        return true;
    }
}
