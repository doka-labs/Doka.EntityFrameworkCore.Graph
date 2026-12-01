namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphWorkset<TNodeKey>
{
    private async Task AppendReferenceCandidatesAsync(
        ReadOnlyMemory<TNodeKey> keys,
        string columns,
        RelationalTypeMapping sequenceMapping,
        CancellationToken cancellationToken
    )
    {
        // WHY: This qualified MySQL session creates MySqlCommand; its DisposeAsync only calls synchronous Dispose.
        // ReSharper disable once UseAwaitUsing
        using var binding = Session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        for (var index = 0; index < keys.Length; index++)
        {
            var parameters = new List<MySqlGraphParameter>(ScopeParameters())
            {
                new("seq", sequenceMapping, checked(++_sequence), false),
            };

            var values = MySqlGraphProjection.Split(Key, keys.Span[index]);
            List<string> arguments =
            [
                "@op",
                "@seq",
            ];

            for (var component = 0; component < _graphParts.Length; component++)
            {
                arguments.Add($$"""@g{{component.ToString(CultureInfo.InvariantCulture)}}""");
            }

            for (var component = 0; component < values.Length; component++)
            {
                var name = "k" + component.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        Key.Components[component].NativeMapping!,
                        values[component],
                        false));

                arguments.Add($$"""@{{name}}""");
            }

            // WHY: Membership and insertion replay one prepared native input without encoding a Host value twice.
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                var parameter = parameters[parameterIndex];
                var native = MySqlGraphCommand.BindNativeParameter(binding, parameter) as MySqlParameter
                    ?? throw new InvalidOperationException("A workset candidate requires its actual native input.");

                parameters[parameterIndex] = parameter with
                {
                    Value = MySqlGraphNativeParameter
                        .CaptureNative(native)
                        .RetainInputValue(),
                };
            }

            if (await ContainsReferenceCandidateAsync(parameters, cancellationToken)
                .ConfigureAwait(false))
            {
                continue;
            }

            await ExecuteBatchCommandAsync(
                    $$"""
                    INSERT INTO {{NextTable}} ({{columns}}) VALUES ({{string.Join(", ", arguments)}})
                    """,
                    parameters,
                    cancellationToken,
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException(
                                "Native workset admission did not create one Next row.");
                        }
                    })
                .ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> ContainsReferenceCandidateAsync(
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        var equality = string.Join(
            " AND ",
            Key.Components.Select((_, index) =>
                $$"""
                {{
                    Quote("K" + index.ToString(CultureInfo.InvariantCulture))
                }} = @k{{
                    index.ToString(CultureInfo.InvariantCulture)
                }}
                """));

        // WHY: One operation exclusively owns its rows. Each physical TEMP occurs once in this native proof.
        var sql = DiscoveryRounds
            ? $$"""
            SELECT EXISTS (SELECT 1 FROM {{VisitedTable}} WHERE {{ScopePredicate()}} AND {{equality}})
            """
            : $$"""
            SELECT EXISTS (SELECT 1 FROM {{NextTable}} WHERE {{ScopePredicate()}} AND
             {{equality}}) OR EXISTS (SELECT 1 FROM {{VisitedTable}} WHERE {{ScopePredicate()}} AND
             {{equality}})
            """;

        var exists = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new InvalidOperationException("The native candidate-existence proof returned no scalar row.");
            }

            exists = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Session.Validate(cancellationToken);

        return exists;
    }

    private async ValueTask<bool> AlreadyVisitedAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var parameters = new List<MySqlGraphParameter>(ScopeParameters());
        var inputs = new string[keys.Length];

        for (var index = 0; index < keys.Length; index++)
        {
            var values = MySqlGraphProjection.Split(Key, keys.Span[index]);
            var fields = new string[values.Length];

            for (var component = 0; component < values.Length; component++)
            {
                var name = "p"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "_"
                    + component.ToString(CultureInfo.InvariantCulture);

                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        Key.Components[component].NativeMapping!,
                        values[component],
                        false));

                fields[component] = $$"""
                    @{{name}} AS {{
                        Quote(
                            "K"
                            + component.ToString(CultureInfo.InvariantCulture))
                    }}
                    """;
            }

            inputs[index] = $$"""SELECT {{string.Join(", ", fields)}}""";
        }

        var equality = string.Join(
            " AND ",
            Key.Components.Select((_, index) =>
            {
                var name = "K" + index.ToString(CultureInfo.InvariantCulture);

                return $$"""{{Column(name, "v")}} = {{Column(name, "p")}}""";
            }));

        var sql = $$"""
            SELECT NOT EXISTS (SELECT 1 FROM ({{string.Join(" UNION ALL ", inputs)}}) AS {{Quote("p")}} WHERE
             NOT EXISTS (SELECT 1 FROM {{VisitedTable}} AS {{Quote("v")}} WHERE {{ScopePredicate("v")}} AND
             {{equality}}))
            """;

        var result = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new InvalidOperationException("The native visited-existence proof returned no scalar row.");
            }

            result = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Native reader disposal must retain an earlier observation or cancellation failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Session.Validate(cancellationToken);

        return result;
    }
}
