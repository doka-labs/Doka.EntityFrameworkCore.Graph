namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Streams old source membership and canonical keys through the existing native input owner.</summary>
internal sealed partial class GraphRelationalHostSourceBefore : IAsyncDisposable
{
    private readonly int _handled;
    private readonly IReadOnlyList<KeyCells> _keys;
    private readonly int _kind;
    private readonly IReadOnlyList<(int ColumnOrdinal, IProperty Property)> _locator;
    private readonly IReadOnlyList<IProperty> _properties;
    private readonly GraphRelationalMutationInputStage _stage;
    private readonly GraphRelationalMutationStore _store;
    private readonly int _valid;
    private bool _disposed;

    private GraphRelationalHostSourceBefore(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationInputStage stage,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<KeyCells> keys,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        int kind,
        int handled,
        int valid
    )
    {
        _store = store;
        Source = source;
        _stage = stage;
        _properties = properties;
        _keys = keys;
        _locator = locator;
        _kind = kind;
        _handled = handled;
        _valid = valid;
    }

    /// <summary>Gets the actual logical source whose old participating physical population was captured.</summary>
    internal GraphSourceDescriptor Source { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _stage
            .DisposeAsync()
            .ConfigureAwait(false);
    }

    /// <summary>Captures the old population in bounded pages before Host persistence changes its joins.</summary>
    internal static async ValueTask<GraphRelationalHostSourceBefore> CaptureAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        var properties = GraphRelationalMutationSelection.Snapshot(store.Binding.Descriptor, source.Metadata);
        List<GraphRelationalMutationInputColumn> fields = [];

        // WHY: Keep each value column name aligned with the physical property index used by the capture projection.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            fields.Add(
                new GraphRelationalMutationInputColumn(
                    "value" + index.ToString(CultureInfo.InvariantCulture),
                    property.GetRelationalTypeMapping(),
                    source,
                    property));
        }

        var keys = CaptureKeyCells(source, fields);

        var integer = store
                .Binding
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(long))
            ?? throw Invalid("An old-source relation requires an exact native Int64 transport.");

        var kind = fields.Count;
        fields.Add(new GraphRelationalMutationInputColumn("kind", integer, null, null));
        var handled = fields.Count;
        fields.Add(new GraphRelationalMutationInputColumn("handled", integer, null, null));
        var valid = fields.Count;
        fields.Add(new GraphRelationalMutationInputColumn("valid", integer, null, null));
        var locator = GraphRelationalSourceQuery
            .Locator(source)
            .Select(property =>
                (ColumnOrdinal: Position(properties, property), Property: property))
            .ToArray();

        var stage = await store
            .CreateInputStageAsync(fields, cancellationToken)
            .ConfigureAwait(false);

        var result = new GraphRelationalHostSourceBefore(
            store,
            source,
            stage,
            properties,
            keys,
            locator,
            kind,
            handled,
            valid);

        try
        {
            await result
                .CaptureRowsAsync(fields.Count, cancellationToken)
                .ConfigureAwait(false);

            return result;
        }
        catch (Exception primary)
        {
            try
            {
                await result
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                store.Boundary.RecordCleanup(cleanup);
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    /// <summary>Adds one stage column per mapped canonical coordinate of each distinct source key.</summary>
    private static List<KeyCells> CaptureKeyCells(
        GraphSourceDescriptor source,
        List<GraphRelationalMutationInputColumn> fields
    )
    {
        List<KeyCells> keys = [];

        for (var index = 0; index < 4; index++)
        {
            var key = index switch
            {
                0 => source.GraphKey,
                1 => source.Key,
                2 => source.SourceKey,
                _ => source.TargetKey,
            };

            if (key is null
                || keys.Any(item => ReferenceEquals(item.Key, key)))
            {
                continue;
            }

            var cells = new int[key.Components.Count];

            for (var component = 0; component < cells.Length; component++)
            {
                var part = key.Components[component];
                cells[component] = -1;

                if (part.Literal is not null)
                {
                    continue;
                }

                cells[component] = fields.Count;
                fields.Add(
                    new GraphRelationalMutationInputColumn(
                        "key"
                        + fields.Count
                            .ToString(CultureInfo.InvariantCulture),
                        part.NativeMapping
                        ?? throw Invalid("A captured canonical coordinate lost its declared native mapping."),
                        null,
                        part.Property?.Metadata));
            }

            keys.Add(new KeyCells(key, cells));
        }

        return keys;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed record KeyCells(
        GraphKeyDescriptor Key,
        IReadOnlyList<int> Cells
    );
}
