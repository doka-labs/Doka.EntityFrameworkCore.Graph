namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    private static async Task SeedExclusionAsync(
        NativeDatabase database,
        string profile,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });

        if (profile == "joined-endpoint")
        {
            seed.AddRange(
                new NativeJoinedNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    PublicId = s_joinedFirst,
                },
                new NativeJoinedNode
                {
                    StorageId = 202,
                    GraphId = 7,
                    PublicId = s_joinedMiddle,
                },
                new NativeJoinedNode
                {
                    StorageId = 303,
                    GraphId = 7,
                    PublicId = s_joinedLast,
                });

            seed.AddRange(
                new NativeJoinedEdge
                {
                    GraphId = 7,
                    FromStorageId = 101,
                    ToStorageId = 202,
                },
                new NativeJoinedEdge
                {
                    GraphId = 7,
                    FromStorageId = 202,
                    ToStorageId = 303,
                });
        }
        else
        {
            for (var node = 1; node <= 6; node++)
            {
                if (profile == "inheritance")
                {
                    var value = node % 2 == 0
                        ? new DerivedHierarchyNode()
                        : new HierarchyNode();

                    value.GraphId = 7;
                    value.Id = node;
                    seed.Add(value);
                }
                else if (profile == "shared-table")
                {
                    seed.Add(
                        new SplitNode
                        {
                            GraphId = 7,
                            Id = node,
                            Detail = new SplitDetail { Payload = "Unmaterialized table-split host data" },
                        });
                }
                else
                {
                    seed.Add(
                        new NativeNode
                        {
                            GraphId = 7,
                            Id = node,
                            Enabled = true,
                        });
                }
            }

            var originals = GraphDirectReadTests.LiteralEdges;

            // WHY: Apply the exclusion profile while seeding originals in their declared fixture order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                var original = originals[index];

                if (profile == "self-rule"
                    && original.From == original.To)
                {
                    continue;
                }

                seed.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = original.From,
                        ToId = original.To,
                        Enabled = true,
                    });
            }
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private sealed class OpaquePredicate
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);

        internal bool Allows(
            long value
        )
        {
            Interlocked.Increment(ref _calls);

            return value > 0;
        }
    }

    private sealed record LargeObservation(
        IReadOnlyList<MatrixObservation> Matrix,
        int PathHops,
        IReadOnlyList<(long From, long To)> PathSteps,
        ReadObservation PathRead
    );

    private sealed record ExclusionObservation(
        GraphSupport Support,
        IReadOnlyList<NativeCommandObservation> InspectionCommands,
        ConnectionState ConnectionBeforeExecution,
        ReadObservation Positive,
        ReadObservation Negative,
        bool HostTransactionPreserved
    );

    /// <summary>A real TPH node root whose discriminator and derived rows remain in ordinary EF roots.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class HierarchyNode : INativeHostEntity
    {
        /// <summary>Records any host construction during observed terminals.</summary>
        public HierarchyNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies an actual second discriminator value in the shared TPH table.</summary>
    public sealed class DerivedHierarchyNode : HierarchyNode;

    /// <summary>A node whose physical table is shared with an ordinary one-to-one host detail.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitNode : INativeHostEntity
    {
        /// <summary>Records any host construction during observed terminals.</summary>
        public SplitNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host-only shared-table detail.</summary>
        public SplitDetail? Detail { get; set; }
    }

    /// <summary>An independently mapped host detail sharing its owner's native primary-key row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitDetail : INativeHostEntity
    {
        /// <summary>Records any host construction during observed terminals.</summary>
        public SplitDetail()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the owner's physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets ordinary host data excluded from graph projections.</summary>
        public string Payload { get; set; } = string.Empty;
    }

    /// <summary>The actual inherited node mapping used by the exclusion control.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InheritanceRouteGraph : GraphAccess<long, long>;

    /// <summary>The actual table-split node mapping used by the exclusion control.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedTableRouteGraph : GraphAccess<long, long>;

    /// <summary>A mapping that intentionally retains the default prohibition of stored self edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SelfRuleRouteGraph : GraphAccess<long, long>;

    private readonly record struct Pair<TNodeKey>(
        TNodeKey From,
        TNodeKey To,
        bool Forward,
        bool Reverse
    );

    private sealed record ReadObservation(
        bool Answer,
        IReadOnlyList<NativeCommandObservation> Commands,
        int HostConstructions,
        int HostMaterializations,
        int OpenReaders
    );

    private sealed record MatrixObservation(
        bool Expected,
        bool RequiresTraversal,
        ReadObservation Selected,
        ReadObservation Reference
    );
}
