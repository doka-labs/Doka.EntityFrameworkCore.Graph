namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphQueryPageBasis<TResult>
{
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

    private static async Task CompleteAsync(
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
