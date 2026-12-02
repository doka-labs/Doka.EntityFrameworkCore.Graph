namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    private sealed class TestBoundary : GraphRelationalMutationBoundary
    {
        private int _effects;

        internal override bool HasQualifiedRollbackMarker => true;
        internal override bool MarkerCreationAttempted => true;
        internal override bool EffectsMayHaveDispatched => _effects != 0;

        // WHY: This storage fixture owns its SQLite transaction and records each real private command dispatch.
        internal override void BeforePrivateEffect() => _effects++;
    }

    /// <summary>Preserves complete graph and node key types in the test model.</summary>
    public sealed class SnapshotGraph : GraphAccess<int, long>;

    /// <summary>Provides a distinct EF model-cache key for the descending test contract.</summary>
    public sealed class DescendingSnapshotContext : SnapshotContext
    {
        /// <summary>Uses the caller-owned SQLite connection.</summary>
        public DescendingSnapshotContext(
            DbContextOptions options
        ) : base(options) { }

        /// <inheritdoc />
        protected override bool IsDescending => true;
    }

    /// <summary>Owns one explicit graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Supplies a nullable ordered index input.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph-instance key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the complete node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the explicitly nullable sort value.</summary>
        public long? Rank { get; set; }

        /// <summary>Gets or sets the second composite sort coordinate.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Gets or sets an integer whose native text order differs from CLR order.</summary>
        public long Converted { get; set; }
    }

    /// <summary>Retains an explicit typed nullable/string composite index key.</summary>
    public readonly record struct CompositeKey
    {
        /// <summary>Creates a key from its explicit mapped components.</summary>
        /// <param name="rank">The nullable first component.</param>
        /// <param name="label">The second component.</param>
        public CompositeKey(
            long? rank,
            string label
        )
        {
            Rank = rank;
            Label = label;
        }

        /// <summary>Gets the nullable first component.</summary>
        public long? Rank { get; }

        /// <summary>Gets the second component.</summary>
        public string Label { get; }
    }
}
