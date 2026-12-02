namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Builds first coverage only inside the already protected original mutation boundary.</summary>
    private static async ValueTask<bool> EnsureAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var row = await FindAsync(store, header, Scope(store, header), cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            _ = await RebuildAsync(store, cancellationToken)
                .ConfigureAwait(false);

            return true;
        }

        await RequireHeaderAsync(store, row, cancellationToken)
            .ConfigureAwait(false);

        return false;
    }

    /// <summary>Checks the complete current publication tuple and its exact retained generation.</summary>
    internal static async Task RequireHeaderAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow header,
        CancellationToken cancellationToken
    )
    {
        var expected = Expected(store);
        var target = header.Value(Property(header.Source, "TargetGeneration"));
        var active = header.Value(Property(header.Source, "ActiveGeneration"));

        if (active is not ulong number
            || number == 0
            || header.Value(Property(header.Source, "ActiveProof")) is not byte proof
            || proof != 1
            || header.Value(Property(header.Source, "ActiveShape")) is not byte[] digest
            || !digest
                .AsSpan()
                .SequenceEqual(expected.Digest))
        {
            throw Invalid("The graph has no complete active coverage tuple for the configured storage shape.");
        }

        if (target is not null
            || header.Value(Property(header.Source, "TargetShape")) is not null)
        {
            _ = RequireOnlineCapture(store, header);
        }

        var table = Table(store, GraphAdjacencyTableRole.Generation);
        using var generation = await FindAsync(store, table, Scope(store, table, number), cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("The active adjacency generation is absent from the retained relation.");

        RequireShape(store, generation, true);
    }

    internal static async IAsyncEnumerable<GraphRelationalMutationRow> GenerationsAsync(
        GraphRelationalMutationStore store,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        bool requireCoverage = true
    )
    {
        var table = Table(store, GraphAdjacencyTableRole.Generation);
        ulong? partial = null;
        ulong? cleaningActive = null;

        if (requireCoverage && store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild)
        {
            var header = Table(store, GraphAdjacencyTableRole.Scope);
            using var owner = await FindAsync(store, header, Scope(store, header), cancellationToken)
                .ConfigureAwait(false);

            if (owner?.Value(Property(header, "TargetGeneration")) is not null)
            {
                partial = RequireOnlineCapture(store, owner);
            }

            cleaningActive = CleaningActive(owner);
        }

        await foreach (var row in store
            .ReadRowsAsync(table, null, null, Scope(store, table), cancellationToken)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            var participation = GraphAdjacencyMaintenance.ClassifyGeneration(
                Number(row, "Generation"),
                partial,
                cleaningActive);

            if (participation is GraphAdjacencyGenerationParticipation.Retiring)
            {
                row.Dispose();

                continue;
            }

            try
            {
                RequireShape(
                    store,
                    row,
                    requireCoverage
                    && participation is GraphAdjacencyGenerationParticipation.Complete);
            }
            catch
            {
                row.Dispose();

                throw;
            }

            yield return row;
        }
    }

    /// <summary>Recognizes only the exact durable retirement owner before skipping complete maintenance.</summary>
    private static ulong? CleaningActive(
        GraphRelationalMutationRow? owner
    )
    {
        if (owner?.Value(Property(owner.Source, "OnlinePhase")) is not (byte)GraphOnlineRebuildStage.Cleaning)
        {
            return null;
        }

        var observed = ObserveOnline(owner, null);

        if (!GraphAdjacencyMaintenance.IsRetiringOnlineOwnership(observed))
        {
            throw Invalid("Retiring partial generations requires coherent committed replacement ownership.");
        }

        // WHY: Cleanup has withdrawn obsolete generations from complete writer ownership.
        // Requiring before coverage would reject writes; repopulation would reverse cleanup.
        return observed.ActiveGeneration;
    }

    /// <summary>Enumerates retirement storage only for targeted dependency withdrawal, never publication.</summary>
    private static async IAsyncEnumerable<GraphRelationalMutationRow> WithdrawnGenerationsAsync(
        GraphRelationalMutationStore store,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (!store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild)
        {
            yield break;
        }

        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var owner = await FindAsync(store, header, Scope(store, header), cancellationToken)
            .ConfigureAwait(false);

        if (CleaningActive(owner) is not { } active)
        {
            yield break;
        }

        await foreach (var row in GenerationsAsync(store, cancellationToken, false)

            // WHY: GenerationsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            if (Number(row, "Generation") == active)
            {
                row.Dispose();

                continue;
            }

            yield return row;
        }
    }

    private static void RequireShape(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        bool requireCoverage
    )
    {
        var expected = Expected(store);
        _ = Number(row, "Generation");

        if (row.Value(Property(row.Source, "ShapeFormat")) is not int format
            || format != expected.Format
            || row.Value(Property(row.Source, "ShapeDigest")) is not byte[] digest
            || !digest
                .AsSpan()
                .SequenceEqual(expected.Digest)
            || row.Value(Property(row.Source, "ShapeDocument")) is not byte[] document
            || !document
                .AsSpan()
                .SequenceEqual(expected.Document)
            || (requireCoverage && row.Value(Property(row.Source, "CoverageValidated")) is not (byte)1))
        {
            throw Invalid("A retained generation has an incompatible complete shape or missing coverage proof.");
        }
    }
}
