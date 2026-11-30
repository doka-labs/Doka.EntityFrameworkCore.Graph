namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Stores one complete composed native scalar projection for count and ordered page reuse.</summary>
/// <remarks>
/// Unsupported output carriers retain the direct reference; no CLR ordering or filtering is substituted.
/// </remarks>
internal sealed partial class GraphQueryPageBasis<TResult> : IAsyncDisposable
{
    private readonly string _address;
    private readonly bool _copyDirect;
    private readonly GraphRelationalInputProjectionLayout _layout;
    private readonly IReadOnlyList<GraphQueryOrder> _order;
    private readonly GraphQueryPageBasisPlatform _platform;
    private bool _created;
    private bool _disposed;
    private long _retained = 1;
    private bool _uncertain;

    private GraphQueryPageBasis(
        GraphQueryPageBasisPlatform platform,
        GraphRelationalInputProjectionLayout layout,
        IReadOnlyList<GraphQueryOrder> order,
        bool copyDirect
    )
    {
        _platform = platform;
        _layout = layout;
        _order = order;
        _copyDirect = copyDirect;
        _address = platform.Sql.DelimitIdentifier(
            "dg_basis_"
            + Guid
                .NewGuid()
                .ToString("N"));

        platform.Execution.Retain(1);
    }

    internal long Count { get; private set; }
    internal bool HasOrderIndex { get; private set; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        try
        {
            if (_created)
            {
                _ = await GraphResultBasisCommand
                    .RunCleanupAsync(
                        _platform.Command(_platform.Drop(_address), true),
                        async command =>
                        {
                            await CompleteAsync(command, CancellationToken.None)
                                .ConfigureAwait(false);

                            return true;
                        })
                    .ConfigureAwait(false);

                _created = false;
            }
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        failure = GraphReadCleanup.Release(_platform.Execution, _retained, failure);
        _retained = 0;

        if (_uncertain || failure is not null)
        {
            var state = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "Result-basis ownership or cleanup is uncertain; abort the Host work unit and discard its session.")
            {
                Data =
                {
                    ["RequiresHostAbort"] = true,
                    ["RequiresSessionDiscard"] = true,
                },
            };

            GraphReadCleanup.Throw(
                failure is null
                    ? state
                    : new AggregateException(state, failure));
        }
    }

    /// <summary>Qualifies the actual scalar shape and preserves the reference when native copy is unproved.</summary>
    internal static async ValueTask<GraphQueryPageBasis<TResult>?> TryOpenAsync(
        GraphQueryRelation<TResult> relation,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var platform = context.PageBasisPlatform;

        if (platform is null
            || !relation.HasStableIdentity
            || relation.RawOrder.Count == 0
            || platform
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(TResult)) is null)
        {
            return null;
        }

        var copyDirect = platform.CanCopyDirect?.Invoke(relation.Raw) ?? true;
        var row = Expression.Parameter(relation.Raw.ElementType, "basisRow");
        List<Expression> cells =
        [
            GraphQueryExpression.Replace(relation.Selector.Body, relation.Selector.Parameters[0], row),
            .. relation.RawOrder.Select(term =>
                GraphQueryExpression.Replace(term.Key.Body, term.Key.Parameters[0], row)),
        ];

        var projection = Expression.Lambda(
            Expression.NewArrayInit(
                typeof(object),
                cells.Select(cell =>
                    Expression.Convert(cell, typeof(object)))),
            row);

        var query = GraphRelationalSourceQuery
            .Select<object?[]>(relation.Raw, projection)
            .TagWith(GraphRelationalInputProjection.Tag);

        if (copyDirect
            && context.Execution.RemainingRetainedRecords is { } remaining and >= 0 and < int.MaxValue)
        {
            query = query.Take((int)remaining + 1);
        }

        DbCommand? prepared = null;
        GraphQueryPageBasis<TResult>? basis = null;
        GraphQueryPageBasis<TResult>? result = null;
        Exception? unqualified = null;
        Exception? failure = null;

        try
        {
            GraphRelationalInputProjectionLayout? layout = null;

            try
            {
                using var capture = new GraphRelationalInputProjectionCapture(platform.Context);
                prepared = query.CreateDbCommand();
                layout = capture.Require(cells.Count);
            }
            catch (GraphQueryException rejected) when (
                rejected.Reason is GraphQueryFailureReason.UnsupportedCombination)
            {
                unqualified = rejected;
            }

            platform.Validate(cancellationToken);

            if (layout is not null
                && GraphResultBasisQualification.Inspect(
                    layout,
                    relation.RawOrder,
                    platform.NumericOrderOnly,
                    copyDirect)
                && (copyDirect
                    || (platform.CanRepeatHostRows is { } qualify
                        && await qualify(relation.Raw, cancellationToken)
                            .ConfigureAwait(false))))
            {
                basis = new GraphQueryPageBasis<TResult>(platform, layout, relation.RawOrder, copyDirect);

                if (await basis
                    .PopulateAsync(prepared!, cancellationToken)
                    .ConfigureAwait(false))
                {
                    result = basis;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(prepared, failure ?? unqualified)
            .ConfigureAwait(false);

        if (ReferenceEquals(failure, unqualified))
        {
            failure = null;
        }

        if (result is null
            || failure is not null)
        {
            failure = await GraphReadCleanup
                .CaptureAsync(basis, failure)
                .ConfigureAwait(false);

            result = null;
        }

        GraphReadCleanup.Throw(failure);

        if (result is not null)
        {
            var accepted = result;
            context.GetOrCreate(accepted, () => accepted);
        }

        return result;
    }

    private string Column(
        int physical
    ) => _platform.Sql.DelimitIdentifier(
        "p"
        + physical.ToString(CultureInfo.InvariantCulture));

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

    private async ValueTask<bool> PopulateCommandAsync(
        DbCommand command,
        DbCommand prepared,
        CancellationToken cancellationToken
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

        var alias = _platform.Sql.DelimitIdentifier("basisSource");
        var fields = _layout.PhysicalAliases.Select((name, index) => $$"""
            {{alias}}.{{_platform.Sql.DelimitIdentifier(name)}} AS {{Column(index)}}
            """);

        var empty = $$"""
            SELECT {{string.Join(", ", fields)}}
            FROM (
            {{prepared.CommandText}}
            ) AS {{alias}}
            WHERE 1 = 0
            """;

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
                    {{string.Join(", ", Enumerable.Range(0, _layout.StoreTypes.Length).Select(Column))}}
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
            command.CommandText = $$"""
                INSERT INTO {{_address}}
                ({{string.Join(", ", Enumerable.Range(0, _layout.StoreTypes.Length).Select(Column))}})
                {{prepared.CommandText}}
                """;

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

        _platform.Validate(cancellationToken);

        return true;
    }

    /// <summary>Reads selected native rows without recomputing the source filter, join or projection.</summary>
    internal IAsyncEnumerable<GraphQueryPageRow<TResult>> ReadAsync(
        GraphPageRequest request,
        GraphPagePosition? position,
        CancellationToken cancellationToken
    ) => GraphResultBasisCommand.StreamAsync(
        () => _platform.Command(string.Empty),
        command => ConfigurePageCommand(command, request, position),
        ReadRow,
        () =>
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _platform.Validate(cancellationToken);
        },
        cancellationToken);

    private GraphQueryPageRow<TResult> ReadRow(
        DbDataReader reader
    )
    {
        var value = GraphRelationalMappedReader.ReadValue(reader, 0, _layout.Mappings[_layout.Ordinals[0]]);
        var keys = new object?[_order.Count];

        for (var index = 0; index < keys.Length; index++)
        {
            keys[index] = GraphRelationalMappedReader.ReadValue(
                reader,
                index + 1,
                _layout.Mappings[_layout.Ordinals[index + 1]]);
        }

        return new GraphQueryPageRow<TResult>((TResult)value!, keys);
    }

    private void ConfigurePageCommand(
        DbCommand command,
        GraphPageRequest request,
        GraphPagePosition? position
    )
    {
        var backward = request is GraphPageRequest.Seek { Direction: SeekDirection.Backward };
        List<string> conditions = [];
        var prefix = "1 = 1";

        if (position is not null)
        {
            for (var index = 0; index < _order.Count; index++)
            {
                var term = _order[index];
                var column = Column(_layout.Ordinals[index + 1]);
                var value = position.Values[index];
                var greater = term.Descending == backward;
                string comparison;
                string equal;

                if (value is null)
                {
                    comparison = greater == term.AscendingNullsFirst
                        ? $$"""{{column}} IS NOT NULL"""
                        : "1 = 0";

                    equal = $$"""{{column}} IS NULL""";
                }
                else
                {
                    var name = "b" + index.ToString(CultureInfo.InvariantCulture);
                    var model = term.PositionConverter?.ConvertFromProvider(value) ?? value;
                    command.Parameters.Add(
                        new GraphRelationalWorkspaceParameter(
                            name,
                            _layout.Mappings[_layout.Ordinals[index + 1]],
                            model,
                            true).Create(command));

                    comparison = $$"""
                        {{column}}{{(greater ? " > @" : " < @")}}{{name}}
                        """;

                    if (greater != term.AscendingNullsFirst)
                    {
                        comparison = $$"""({{column}} IS NULL OR {{comparison}})""";
                    }

                    equal = $$"""{{column}} = @{{name}}""";
                }

                conditions.Add($$"""({{prefix}} AND {{comparison}})""");
                prefix += $$""" AND {{equal}}""";
            }
        }

        var order = _order.Select((term, index) => $$"""
            {{Column(_layout.Ordinals[index + 1])}}{{(term.Descending != backward ? " DESC" : " ASC")}}
            """);

        var mapping = _platform
            .Context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(long))!;

        command.Parameters.Add(
            new GraphRelationalWorkspaceParameter("take", mapping, (long)request.Take, false)
                .Create(command));

        var skip = request is GraphPageRequest.Offset offset
            ? offset.Skip
            : 0;

        command.Parameters.Add(new GraphRelationalWorkspaceParameter("skip", mapping, skip, false).Create(command));
        command.CommandText = $$"""
            SELECT {{string.Join(", ", _layout.Ordinals.Select(Column))}}
            FROM {{_address}}{{
                (conditions.Count == 0
                    ? ""
                    : $$""" WHERE {{string.Join(" OR ", conditions)}}""")
            }}
            ORDER BY {{string.Join(", ", order)}}
            LIMIT @take
            OFFSET @skip
            """;
    }

    private static async ValueTask CompleteAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        _ = await GraphResultBasisCommand
            .ReadAsync(
                command,
                async (reader, operationCancellationToken) =>
                {
                    do
                    {
                        if (await reader
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            throw new GraphQueryException(
                                GraphQueryFailureReason.QualificationUndetermined,
                                "Native result-basis creation or copying returned an unexpected row.");
                        }
                    } while (await reader
                        .NextResultAsync(operationCancellationToken)
                        .ConfigureAwait(false));

                    return true;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
