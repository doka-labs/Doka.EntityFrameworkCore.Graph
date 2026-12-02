namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns one closed, budgeted feature write set under the original protected mutation transaction.</summary>
internal sealed partial class GraphRelationalTemporalWritePlan : IDisposable
{
    private readonly List<Effect> _effects = [];
    private readonly GraphRelationalMutationRow _owner;
    private readonly GraphRelationalMutationStore _store;
    private bool _disposed;

    private GraphRelationalTemporalWritePlan(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner
    )
    {
        _store = store;
        _owner = owner;
    }

    internal bool Changed => _effects.Count != 0;

    /// <summary>Child replacements use native before images; inline scalar writes use bounded point images.</summary>
    internal bool RequiresDatabaseBeforeImages => _effects.Any(effect => IsChild(effect.Source));

    private GraphTimePolicy Policy => _store.Binding.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // WHY: Keep ordered index access to release retained values in their existing cleanup order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            _effects[index]
                .Before
                ?.Dispose();

            _effects[index]
                .After
                ?.Dispose();
        }

        _store.Execution.Release(_effects.Count);
        _effects.Clear();
    }

    internal static async ValueTask<GraphRelationalTemporalWritePlan> CreateAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet? windows,
        string? durationName,
        GraphDurationProfile? profile,
        TimeSpan? constant,
        CancellationToken cancellationToken
    )
    {
        var plan = new GraphRelationalTemporalWritePlan(store, owner);

        try
        {
            if (durationName is null)
            {
                await plan
                    .AvailabilityAsync(operation, windows!, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await plan
                    .DurationAsync(durationName, profile, constant, cancellationToken)
                    .ConfigureAwait(false);
            }

            return plan;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(plan, primary));

            throw;
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private void Add(
        GraphSourceDescriptor source,
        GraphRelationalMutationRow? before,
        IReadOnlyDictionary<IProperty, object?>? after
    )
    {
        if (before is not null
            && after is not null
            && after.Keys.Any(property => property.IsPrimaryKey()
                || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save))
        {
            throw Unsupported("A temporal update cannot change an identity or nonwritable mapped destination.");
        }

        if (before is null
            && after is not null)
        {
            after = GraphMutationValues.CreationValues(source, after, null);
        }

        GraphRelationalMutationRow? captured = null;
        GraphMutationValues.Claims? claims = null;
        var retained = false;

        try
        {
            captured = before is null
                ? null
                : new GraphRelationalMutationRow(source, before.Values, _store.Execution);

            if (after is not null)
            {
                claims = new GraphMutationValues.Claims(_store.Execution);

                foreach (var pair in after)
                {
                    claims.Add(pair.Key, pair.Value);
                }
            }

            _store.Execution.Retain(1);
            retained = true;
            _effects.Add(new Effect(source, captured, claims));
        }
        catch
        {
            captured?.Dispose();
            claims?.Dispose();

            if (retained)
            {
                _store.Execution.Release(1);
            }

            throw;
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal async Task ApplyAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to apply retained temporal effects in their recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            _store.Execution.Checkpoint(cancellationToken);
            var effect = _effects[index];
            var before = effect.Before;
            var after = effect.After?.Values;

            if (after is null)
            {
                if (await _store
                        .DeleteAsync(before!, cancellationToken)
                        .ConfigureAwait(false)
                    != 1
                    || await _store
                        .MatchAsync(before!, new Dictionary<IProperty, object?>(), cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Invalid("The temporal delete did not remove exactly its protected physical row.");
                }

                await FinishChildAsync(before, null, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (before is null)
            {
                var generated = await _store
                    .InsertAsync(effect.Source, after, [], cancellationToken)
                    .ConfigureAwait(false);

                var values = after.ToDictionary(pair => pair.Key, pair => pair.Value);

                foreach (var pair in generated)
                {
                    values[pair.Key] = pair.Value;
                }

                using var inserted = new GraphRelationalMutationRow(effect.Source, values, _store.Execution);

                if (!await _store
                    .MatchAsync(inserted, after, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The actual inserted temporal row differs from its closed write plan.");
                }

                using var actual = await ReloadChildAsync(inserted, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("The inserted temporal child did not enter its declared graph source.");

                await FinishChildAsync(null, actual, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (await _store
                    .UpdateAsync(before, after, cancellationToken)
                    .ConfigureAwait(false)
                != 1
                || !await _store
                    .MatchAsync(before, after, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("The temporal update did not persist exactly its protected mapped assignments.");
            }
            else if (IsChild(effect.Source))
            {
                using var actual = await ReloadChildAsync(before, cancellationToken)
                    .ConfigureAwait(false);

                await FinishChildAsync(before, actual, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private Task FinishChildAsync(
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    ) => IsChild((before ?? after!).Source)
        ? _store.FinishDerivedStateAsync(before, after, cancellationToken)
        : Task.CompletedTask;

    private static bool IsChild(
        GraphSourceDescriptor source
    ) => source.Kind is not
        (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge);

    private async ValueTask<GraphRelationalMutationRow?> ReloadChildAsync(
        GraphRelationalMutationRow before,
        CancellationToken cancellationToken
    )
    {
        var locator = before.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("A temporal child has no complete physical locator.");

        var predicates = locator.ToDictionary(property => property, before.Value);
        GraphRelationalMutationRow? selected = null;

        try
        {
            await foreach (var row in _store
                .ReadRowsAsync(
                    before.Source,
                    null,
                    null,
                    predicates,
                    cancellationToken)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (selected is not null)
                {
                    row.Dispose();

                    throw Invalid("A temporal child locator identified multiple actual physical rows.");
                }

                selected = row;
            }

            return selected;
        }
        catch
        {
            selected?.Dispose();

            throw;
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private static void Put(
        Dictionary<IProperty, object?> values,
        GraphRoleDescriptor role,
        object? value
    ) => GraphTemporalWriteValues.Put(values, role, value);

    private IEnumerable<GraphSourceDescriptor> Children(
        GraphSourceDescriptor source
    ) => _store.Binding.Descriptor.Sources.Where(child => child.OwnerPath == source.Path);

    private static GraphMutationRejectedException Invalid(
        string message
    ) => GraphRelationalMutationRows.Invariant(message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record Effect(
        GraphSourceDescriptor Source,
        GraphRelationalMutationRow? Before,
        GraphMutationValues.Claims? After
    );
}
