namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Maintains configured derived rows inside the original protected Host mutation boundary.</summary>
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>
    /// Gets an authorized private role from the finalized descriptor, never from caller-supplied names.
    /// </summary>
    internal static GraphSourceDescriptor Table(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role
    )
    {
        var descriptor = store.Binding.Descriptor;
        var table = descriptor.Adjacency!.Tables.Single(item => item.Role == role);
        var entity = descriptor
                .Sources[0]
                .Metadata
                .Model
                .FindEntityType(table.EntityName)
            ?? throw Invalid("A configured adjacency role is absent from the actual captured model.");

        return GraphRelationalMutationPhysicalSources.Get(descriptor, entity);
    }

    internal static IProperty Property(
        GraphSourceDescriptor table,
        string name
    ) => table.Metadata.FindProperty(name) ?? throw Invalid("A configured adjacency coordinate is absent.");

    /// <summary>Uses canonical graph components for the copied native scope columns.</summary>
    internal static Dictionary<IProperty, object?> Scope(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        ulong? generation = null
    ) => Scope(store.Binding.Descriptor, store.GraphKey, table, generation);

    /// <summary>Shares the exact copied native scope tuple with lifecycle protection.</summary>
    internal static Dictionary<IProperty, object?> Scope(
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        GraphSourceDescriptor table,
        ulong? generation = null
    )
    {
        var key = definition.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        var values = new Dictionary<IProperty, object?>();

        if (key is null)
        {
            values.Add(Property(table, "ScopeSlot"), (byte)1);
        }
        else
        {
            var parts = graphKey.Split(key);

            for (var index = 0; index < parts.Length; index++)
            {
                values.Add(Property(table, "S" + index.ToString(CultureInfo.InvariantCulture)), parts[index]);
            }
        }

        if (generation is { } number)
        {
            values.Add(Property(table, "Generation"), number);
        }

        return values;
    }

    internal static async ValueTask<GraphRelationalMutationRow?> FindAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?> identity,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? found = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    table,
                    null,
                    null,
                    identity,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (found is not null)
                {
                    row.Dispose();
                    throw Invalid("A complete derived identity resolves to multiple physical rows.");
                }

                found = row;
            }

            return found;
        }
        catch
        {
            found?.Dispose();

            throw;
        }
    }

    private static bool Has(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role
    ) => store.Binding.Descriptor.Adjacency!.Tables.Any(table => table.Role == role);

    internal static ulong Number(
        GraphRelationalMutationRow row,
        string name
    ) => row.Value(Property(row.Source, name)) is ulong value and > 0
        ? value
        : throw Invalid("A stored private adjacency reference is not a positive mapped counter.");

    private static bool Structural(
        GraphSourceDescriptor? source
    ) => source?.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge;

    internal static GraphMutationRejectedException Invalid(
        string message
    ) => GraphRelationalMutationRows.Invariant(message);

    private static GraphRelationalAdjacencyShape Expected(
        GraphRelationalMutationStore store
    ) => GraphRelationalAdjacencyShape.For(
        store.Binding.Descriptor.Adjacency!.StorageShape
        ?? throw Invalid("A configured adjacency generation lacks its complete storage shape."));
}
