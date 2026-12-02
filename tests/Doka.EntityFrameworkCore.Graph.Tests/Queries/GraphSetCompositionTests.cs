namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices1 = [1];
    private static readonly int[] s_indices1And2And3 = [1, 2, 3];

    private static string Binding<T>(
        GraphQuery<T> query
    ) => GraphQueryFingerprint.Create(query.Plan.RootPositionBinding, query.Plan.PositionExpressions, []);

    private static GraphQueryPlan<T> Plan<T>(
        GraphQueryRelation<T> relation
    ) => new(
        new GraphQueryOptions(),
        relation,
        relation.Raw.Provider,
        "composition-test",
        [],
        () => { },
        _ => GraphSupport.Supported,
        (_, _) => ValueTask.FromResult(relation),
        describe: () => relation);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryFingerprintGraph : GraphAccess<int, byte[], int>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryFingerprintNode
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public byte[] Key { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryFingerprintEdge
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public byte[] From { get; set; } = [];
        public byte[] To { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintGraph : GraphAccess<FingerprintKey, FingerprintKey, int>;

    public sealed class FingerprintKey
    {
        public FingerprintKey()
        {
            Unused = "canonical";
        }

        public FingerprintKey(
            int id,
            string unused
        )
        {
            Id = id;
            Unused = unused;
        }

        public static int UnmappedGetterReads { get; set; }

        public int Id { get; set; }
        public string Unused { get; }

        // WHY: The test asserts that Graph never reads this getter.
        // ReSharper disable once UnusedMember.Global
        public int Unmapped
        {
            get
            {
                UnmappedGetterReads++;

                throw new InvalidOperationException(
                    "An unmapped key getter must not be evaluated for key "
                    + Id.ToString(CultureInfo.InvariantCulture)
                    + ".");
            }
        }

        public void MoveTo(
            int id
        ) => Id = id;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintInstance
    {
        public int Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintNode
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public int Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FingerprintEdge
    {
        public int StorageId { get; set; }
        public int GraphId { get; set; }
        public int FromId { get; set; }
        public int ToId { get; set; }
    }

    private sealed class UnusedEntities : GraphNodeEntityProjection<int, int>
    {
        internal override GraphQueryRelation<TEntity> Project<TEntity>(
            GraphQueryRelation<NodeReference<int, int>> nodes
        ) => throw new InvalidOperationException("This test does not select Host entities.");
    }

    private readonly record struct OrderCode(
        string Value
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class NullableOrderRow
    {
        public int Id { get; set; }
        public OrderCode? Code { get; set; }
    }

    private sealed record NativeEdge(
        int Source,
        int Target,
        bool Reversed
    );

    private sealed record NativeNode(
        int Kind,
        int Id
    );

    private sealed record ResourceKey(
        int Kind,
        int Id
    );

    private sealed record HostRow(
        int Kind,
        int Id,
        string Name
    );

    // WHY: This test double stands in for a resource that the code under test releases only through DisposeAsync.
    private sealed class Owner : IAsyncDisposable
    {
        private readonly List<string> _events;
        private readonly Exception? _failure;
        private readonly string _name;

        internal Owner(
            string name,
            List<string> events,
            Exception? failure = null
        )
        {
            _name = name;
            _events = events;
            _failure = failure;
        }

        public ValueTask DisposeAsync()
        {
            _events.Add(_name);

            return _failure is null
                ? ValueTask.CompletedTask
                : ValueTask.FromException(_failure);
        }
    }
}
