namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalNodeWorkset<TNodeKey>
    where TNodeKey : notnull
{
    /// <inheritdoc />
    internal override async ValueTask<GraphWorksetPortion<TNodeKey>?> ReadCurrentAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        Validate(cancellationToken);

        if (_portionActive)
        {
            throw new InvalidOperationException("The active Current portion must finish before another is read.");
        }

        var command = _session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        await using var commandDisposal = command.ConfigureAwait(false);

        var values = ScopeParameters();

        if (_discoveryRounds)
        {
            values.Add(Parameter("Sequence", _roundStart, "round_start"));
            values.Add(Parameter("Sequence", _roundEnd, "round_end"));
        }

        var parameters = values
            .Select(parameter => parameter.Create(command))
            .Cast<object>()
            .ToArray();

        var sql = CurrentRelationSql();
        var root = _session
            .Context
            .Set<Dictionary<string, object>>(_metadata.Name)
            .FromSqlRaw(sql, parameters)
            .AsNoTracking()
            .Where(row => EF.Property<long>(row, "Sequence") > _continuation)
            .OrderBy(row => EF.Property<long>(row, "Sequence"));

        var row = Expression.Parameter(typeof(Dictionary<string, object>), "frontier");
        var projection = Expression.New(
            typeof(FrontierRow)
                .GetConstructors()
                .Single(),
            GraphRelationalProjection.Property(row, _metadata.FindProperty("Sequence")!),
            GraphSetResultKey.Build(_key, "K", row, _metadata));

        var query = GraphRelationalSourceQuery.Select<FrontierRow>(root, Expression.Lambda(projection, row));
        var rows = await GraphRelationalRows<FrontierRow>
            .ReadAsync(query, Execution, maximum, cancellationToken)
            .ConfigureAwait(false);

        if (rows is null)
        {
            return null;
        }

        if (rows.Count == 0)
        {
            rows.Dispose();

            return null;
        }

        _portionActive = true;
        var first = rows[0].Sequence;
        var last = rows[^1].Sequence;

        return new GraphWorksetPortion<TNodeKey>(
            new FrontierNodes(rows),
            first,
            last,
            () =>
            {
                _portionActive = false;
                _continuation = last;
                rows.Dispose();
            });
    }

    /// <summary>
    /// Builds only the acknowledged native role's quoted identifiers; request values stay parameters.
    /// </summary>
    private string CurrentRelationSql()
    {
        if (!_roles.Contains(_current))
        {
            throw new InvalidOperationException("Only this operation's owned Current role can be read.");
        }

        // WHY: FromSql is needed for a native temporary/installed address. This SQL is constructed
        // solely from its existing creation receipt and quoted finite mapping; no input supplies SQL text.
        var round = _discoveryRounds
            ? $$"""
             AND {{Quote("Sequence")}} > {{ParameterName("round_start")}}
            AND {{Quote("Sequence")}} <= {{ParameterName("round_end")}}
            """
            : "";

        return $$"""SELECT {{Join(Columns())}} FROM {{_current.Address}} WHERE {{Scope()}}{{round}}""";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record FrontierRow(
        long Sequence,
        TNodeKey Key
    );

    /// <summary>Projects the already reserved page without retaining a second collection of node keys.</summary>
    private sealed class FrontierNodes : IReadOnlyList<TNodeKey>
    {
        private readonly GraphRelationalRows<FrontierRow> _rows;

        public FrontierNodes(
            GraphRelationalRows<FrontierRow> rows
        )
        {
            _rows = rows;
        }

        public int Count => _rows.Count;

        public TNodeKey this[
            int index
        ] => _rows[index].Key;

        public IEnumerator<TNodeKey> GetEnumerator()
        {
            for (var index = 0; index < _rows.Count; index++)
            {
                yield return _rows[index].Key;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
