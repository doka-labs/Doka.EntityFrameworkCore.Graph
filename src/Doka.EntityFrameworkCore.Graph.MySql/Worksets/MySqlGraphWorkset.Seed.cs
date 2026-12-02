namespace Doka.EntityFrameworkCore.Graph.MySql;

internal abstract partial class MySqlGraphWorkset<TNodeKey>
{
    internal override async Task SeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        EnsureLive(cancellationToken);

        if (_visitedCount != 0)
        {
            throw new InvalidOperationException("A workset may be seeded only once.");
        }

        if (DiscoveryRounds)
        {
            await AddDiscoveryBatchAsync(new[] { key }, cancellationToken)
                .ConfigureAwait(false);

            _currentCount = 1;
            _nextCount = 0;
            _roundEnd = _sequence;

            return;
        }

        await InsertSeedAsync(key, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task InsertSeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        Session.Execution.Retain(3);
        _pendingUnits += 2;

        try
        {
            var parameters = new List<MySqlGraphParameter>(ScopeParameters());
            var sequence = checked(++_sequence);
            parameters.Add(
                new MySqlGraphParameter(
                    "seq",
                    _row.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                    sequence,
                    false));

            var values = MySqlGraphProjection.Split(Key, key);

            // WHY: Append values SQL fragments in their current coordinate order within InsertSeedAsync.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < values.Length; index++)
            {
                parameters.Add(
                    new MySqlGraphParameter(
                        "k" + index.ToString(CultureInfo.InvariantCulture),
                        Key.Components[index].NativeMapping!,
                        values[index],
                        false));
            }

            var columns = string.Join(
                ", ",
                Columns()
                    .Select(Quote));

            var graphArguments = string.Concat(
                _graphParts.Select((_, index) =>
                    $$""", @g{{index.ToString(CultureInfo.InvariantCulture)}}"""));

            var keyArguments = string.Concat(
                values.Select((_, index) =>
                    $$""", @k{{index.ToString(CultureInfo.InvariantCulture)}}"""));

            var arguments = $$"""@op, @seq{{graphArguments}}{{keyArguments}}""";

            await ExecuteBatchCommandAsync(
                    $$"""INSERT INTO {{VisitedTable}} ({{columns}}) VALUES ({{arguments}})""",
                    parameters,
                    cancellationToken,

                    // WHY: The native affected-row count must match the expected effect.
                    // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException("The native seed did not create one visited row.");
                        }

                        _visitedCount++;
                        _pendingUnits--;
                    })
                .ConfigureAwait(false);

            await ExecuteBatchCommandAsync(
                    $$"""INSERT INTO {{CurrentTable}} ({{columns}}) VALUES ({{arguments}})""",
                    parameters,
                    cancellationToken,

                    // WHY: The native affected-row count must match the expected effect.
                    // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException("The native seed did not create one Current row.");
                        }

                        _currentCount++;
                        _pendingUnits--;
                    })
                .ConfigureAwait(false);

            Session.Validate(cancellationToken);
        }
        catch
        {
            _failed = true;

            throw;
        }
        finally
        {
            Session.Execution.Release(1);
        }
    }

    /// <summary>Binds one identity-keyed VALUES tuple per key with its next workset sequence.</summary>
    private string[] IdentityRows(
        ReadOnlySpan<TNodeKey> keys,
        RelationalTypeMapping sequenceMapping,
        List<MySqlGraphParameter> parameters
    )
    {
        var capacity = keys.Length;
        var rows = new string[capacity];

        for (var index = 0; index < capacity; index++)
        {
            var suffix = index.ToString(CultureInfo.InvariantCulture);
            var sequenceName = "s" + suffix;
            parameters.Add(new MySqlGraphParameter(sequenceName, sequenceMapping, checked(++_sequence), false));
            var values = MySqlGraphProjection.Split(Key, keys[index]);
            var arguments = new List<string>
            {
                "@op",
                $$"""@{{sequenceName}}""",
            };

            for (var component = 0; component < _graphParts.Length; component++)
            {
                arguments.Add($$"""@g{{component.ToString(CultureInfo.InvariantCulture)}}""");
            }

            for (var component = 0; component < values.Length; component++)
            {
                var name = "k" + suffix + "_" + component.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        Key.Components[component].NativeMapping!,
                        values[component],
                        false));

                arguments.Add($$"""@{{name}}""");
            }

            rows[index] = $$"""({{string.Join(", ", arguments)}})""";
        }

        return rows;
    }

    /// <summary>
    /// Selects the rows staged by one batch and joins them with visited rows by their identity columns.
    /// </summary>
    private (List<MySqlGraphParameter> Parameters, string Range, string Join) AddedRange(
        IReadOnlyList<string> columns,
        RelationalTypeMapping sequenceMapping,
        long first
    )
    {
        var rangeParameters = new List<MySqlGraphParameter>(ScopeParameters())
        {
            new("lo", sequenceMapping, first, false),
            new("hi", sequenceMapping, _sequence, false),
        };

        var range = $$"""
            {{ScopePredicate("n")}} AND {{Column("Sequence", "n")}} > @lo AND {{Column("Sequence", "n")}}
             <= @hi
            """;

        var identity = columns
            .Where(name => name != "Sequence")
            .ToArray();

        var join = string.Join(
            " AND ",
            identity.Select(name =>
                $$"""{{Column(name, "n")}} = {{Column(name, "v")}}"""));

        return (rangeParameters, range, join);
    }
}
