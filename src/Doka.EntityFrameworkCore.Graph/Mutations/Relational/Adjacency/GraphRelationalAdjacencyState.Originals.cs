namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Builds native orientations from the existing shared structural contract.</summary>
    private static async ValueTask<long> PutOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken,
        bool createMissingNodes = false
    )
    {
        using var endpoints = await EndpointsAsync(store, original, cancellationToken)
            .ConfigureAwait(false);

        return await GraphAdjacencyMaintenance
            .PublishOriginalAsync<RelationalPublicationRows, GraphAdjacencyPublishedRow>(
                new RelationalPublicationRows(
                    store,
                    generation,
                    original,
                    endpoints,
                    createMissingNodes),
                createMissingNodes
                    ? GraphAdjacencyGenerationParticipation.Partial
                    : GraphAdjacencyGenerationParticipation.Complete,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Checks exact owner payloads and both orientations without granting a missing row coverage.</summary>
    private static async Task RequireOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken
    )
    {
        using var endpoints = await EndpointsAsync(store, original, cancellationToken)
            .ConfigureAwait(false);

        var references = await GraphAdjacencyMaintenance
            .ResolveReferencesAsync(
                new RelationalPublicationRows(store, generation, original, endpoints, false, false),
                cancellationToken)
            .ConfigureAwait(false);

        _ = await GraphAdjacencyMaintenance
            .ReadContributionAsync(
                new RelationalContributionRows(store, generation, original, endpoints),
                references,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static Task RemoveOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken,
        GraphAdjacencyGenerationParticipation participation = GraphAdjacencyGenerationParticipation.Complete
    ) => GraphAdjacencyMaintenance.WithdrawOriginalAsync<RelationalWithdrawalRows, ulong?>(
        new RelationalWithdrawalRows(store, generation, original),
        participation,
        participation is GraphAdjacencyGenerationParticipation.Retiring
            ? GraphAdjacencyWithdrawalIntent.Retiring
            : GraphAdjacencyWithdrawalIntent.PreparedAfterHost,
        cancellationToken);

    private static Dictionary<IProperty, object?> ArcValues(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor arc,
        ulong generation,
        GraphRelationalMutationRow original,
        ulong? compact,
        Endpoints endpoints,
        ulong? from,
        ulong? to,
        int orientation
    )
    {
        var values = OriginalValues(store, arc, generation, original, compact);
        GraphAdjacencyRowEncoding.AddArc(
            values,
            endpoints.Kind,
            endpoints.Arcs,
            orientation,
            from is not null,
            from,
            to,
            new RelationalRowValues(store, arc, endpoints.From),
            new RelationalRowValues(store, arc, endpoints.To));

        return values;
    }

    private static Dictionary<IProperty, object?> OwnerIdentity(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        ulong generation,
        GraphRelationalMutationRow original,
        ulong? compact
    )
    {
        var values = Scope(store, table, generation);

        if (store.Binding.Descriptor.IsMultigraph)
        {
            AddLogical(values, table, original);
        }
        else if (compact is { } number)
        {
            values.Add(Property(table, "Original"), number);
        }
        else
        {
            AddOriginalWitness(store, values, table, original);
        }

        return values;
    }

    private static Dictionary<IProperty, object?> OriginalValues(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        ulong generation,
        GraphRelationalMutationRow original,
        ulong? compact
    )
    {
        var values = Scope(store, table, generation);
        var decoder = compact is null
            ? store.Binding.Descriptor.Adjacency!.Originals.Single(item =>
                item.SourcePaths.Contains(original.Source.Path))
            : null;

        var reader = new RelationalRowValues(store, table, original);
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            store.Binding.Descriptor.IsMultigraph,
            compact,
            table.Metadata.FindProperty("Original"),
            decoder,
            reader);

        if (decoder is not null)
        {
            GraphAdjacencyRowEncoding.AddOriginalWitness(values, decoder, reader);
        }

        return values;
    }

    private static void AddLogical(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor table,
        GraphRelationalMutationRow original
    )
    {
        var reader = new RelationalRowValues(null, table, original);
        GraphAdjacencyRowEncoding.AddCanonical(values, "L", reader.CanonicalValues(), reader);
    }

    private static void AddOriginalWitness(
        GraphRelationalMutationStore store,
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor table,
        GraphRelationalMutationRow original
    )
    {
        var decoder = store.Binding.Descriptor.Adjacency!.Originals.Single(item =>
            item.SourcePaths.Contains(original.Source.Path));

        var reader = new RelationalRowValues(store, table, original);
        GraphAdjacencyRowEncoding.AddOriginalHeader(values, false, null, null, decoder, reader);
        GraphAdjacencyRowEncoding.AddOriginalWitness(values, decoder, reader);
    }
}
