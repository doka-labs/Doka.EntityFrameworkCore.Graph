namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphTemporalWritePlan
{
    internal async Task RequireAffectedAsync(
        Func<GraphSourceDescriptor, IReadOnlyDictionary<IProperty, object?>, CancellationToken, ValueTask> consume,
        CancellationToken operationCancellationToken
    )
    {
        operationCancellationToken.ThrowIfCancellationRequested();

        // WHY: RequireAffectedAsync walks _effects in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (effect.Before is { } before)
            {
                await consume(effect.Source, before, operationCancellationToken)
                    .ConfigureAwait(false);
            }

            if (effect.After is { } after)
            {
                var merged = effect.Before?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? [];

                foreach (var pair in after)
                {
                    merged[pair.Key] = pair.Value;
                }

                await consume(effect.Source, merged, operationCancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    internal async Task ApplyAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: ApplyAsync walks _effects in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];
            var table = new MySqlGraphMutationTable(
                effect.Source.Metadata,
                _protection.Binding.Context.GetService<ISqlGenerationHelper>());

            var address = effect.Before is null
                ? null
                : MySqlGraphSourceQuery
                    .Locator(effect.Source)
                    .ToDictionary(property => property, property => effect.Before[property]);

            Dictionary<IProperty, object?>? inserted = null;
            int affected;

            if (effect.After is null)
            {
                affected = await table
                    .DeleteAsync(_protection, address!, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (address is null)
            {
                var actual = await table
                    .InsertReturningAsync(_protection, effect.After, cancellationToken)
                    .ConfigureAwait(false);

                inserted = actual.ToDictionary(pair => pair.Key, pair => pair.Value);
                affected = 1;
            }
            else
            {
                affected = await table
                    .UpdateAsync(_protection, address, effect.After, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (affected != 1)
            {
                throw Invalid("The temporal effect did not affect exactly its protected physical row.");
            }

            var expected = inserted ?? address!.ToDictionary(pair => pair.Key, pair => pair.Value);

            if (effect.After is not null)
            {
                foreach (var pair in effect.After)
                {
                    expected[pair.Key] = pair.Value;
                }
            }

            await RequirePersistedAsync(table, expected, effect.After is not null, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task RequirePersistedAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> expected,
        bool exists,
        CancellationToken cancellationToken
    )
    {
        List<MySqlGraphParameter> parameters = [];
        var predicate = table.Match(expected, parameters);
        RelationalDataReader? read = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphCommand
                .ReadAsync(
                    _protection.Frame.Lease,
                    _protection.Frame.Execution,
                    $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await read
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                != exists)
            {
                throw Invalid("The actual persisted temporal effect differs from its closed write plan.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(_protection.Frame.Boundary, read, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }
}
