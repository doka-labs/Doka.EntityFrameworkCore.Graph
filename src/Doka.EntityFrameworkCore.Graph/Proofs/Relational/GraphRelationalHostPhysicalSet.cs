namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Deduplicates protected physical locators through the existing indexed native input-stage owner.</summary>
internal sealed class GraphRelationalHostPhysicalSet : IAsyncDisposable
{
    private readonly IReadOnlyList<(int ColumnOrdinal, IProperty Property)> _locator;
    private readonly GraphRelationalMutationInputStage _stage;
    private readonly GraphRelationalMutationStore _store;

    private GraphRelationalHostPhysicalSet(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationInputStage stage,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator
    )
    {
        _store = store;
        Source = source;
        _stage = stage;
        _locator = locator;
    }

    internal GraphSourceDescriptor Source { get; }

    public ValueTask DisposeAsync() => _stage.DisposeAsync();

    internal static async ValueTask<GraphRelationalHostPhysicalSet> CreateAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        var key = source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw GraphRelationalMutationRows.Invariant("An incident identity requires a complete physical key.");

        var columns = new GraphRelationalMutationInputColumn[key.Count];
        var locator = new (int ColumnOrdinal, IProperty Property)[key.Count];

        for (var index = 0; index < key.Count; index++)
        {
            var property = key[index];
            columns[index] = new GraphRelationalMutationInputColumn(
                "key" + index.ToString(CultureInfo.InvariantCulture),
                property.GetRelationalTypeMapping(),
                source,
                property);

            locator[index] = (index, property);
        }

        var stage = await store
            .CreateInputStageAsync(columns, cancellationToken)
            .ConfigureAwait(false);

        return new GraphRelationalHostPhysicalSet(store, source, stage, locator);
    }

    internal ValueTask<bool> ContainsAsync(
        GraphRelationalMutationRow point,
        CancellationToken cancellationToken
    ) => _stage.ContainsPhysicalAsync(_store.Binding.Descriptor, point, _locator, cancellationToken);

    internal ValueTask<long?> FindOrdinalAsync(
        GraphRelationalMutationRow point,
        CancellationToken cancellationToken
    ) => _stage.FindPhysicalOrdinalAsync(_store.Binding.Descriptor, point, _locator, cancellationToken);

    internal ValueTask<bool> AddAsync(
        GraphRelationalMutationRow point,
        CancellationToken cancellationToken
    )
    {
        var values = new object?[_locator.Count];

        for (var index = 0; index < values.Length; index++)
        {
            values[index] = point.Value(_locator[index].Property);
        }

        return _stage.AppendUniquePhysicalAsync(_store.Binding.Descriptor, point, _locator, values, cancellationToken);
    }
}
