namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    private static void ConfigureBinarySnapshots(
        ModelBuilder model
    )
    {
        // WHY: Pin Enumerable so C# 14 cannot insert Span conversions that the expression interpreter rejects.
        model
            .Entity<BasicEdge>()
            .Property(row => row.BinaryPayload)
            .Metadata
            .SetValueComparer(
                new ValueComparer<byte[]?>(
                    (left, right) => left == null
                        ? right == null
                        : right != null && Enumerable.SequenceEqual(left, right),
                    value => value == null
                        ? 0
                        : value.Length,
                    value => value));

        model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge =>
            edge.WhereSource(row => row.BinaryPayload != null)));
    }

    private static GraphHostProofPropertySelection StorageOutput(
        HostProofTestFixture fixture,
        IUpdateEntry entry
    ) => fixture.State.Index.Find(entry.EntityType)!.GeneratedOutputs
        .Single(item => item.Metadata.Name is "StorageId");

    private static void ConfigureSnapshots(
        ModelBuilder model,
        SnapshotControl snapshots
    )
    {
        // WHY: This separate factory keeps the retained comparer closure limited to its control.
        // A test's later entry/fixture captures must never become part of a model expression closure.
        model
            .Entity<BasicNode>()
            .Property(row => row.StorageId)
            .Metadata
            .SetValueComparer(
                new ValueComparer<long>(
                    (left, right) => left == right,
                    value => value.GetHashCode(),
                    value => snapshots.Take(value)));
    }

    private sealed class SnapshotControl
    {
        internal Exception? Failure { get; set; }

        internal long Take(
            long value
        )
        {
            if (Failure is { } failure)
            {
                throw failure;
            }

            return value;
        }
    }
}
