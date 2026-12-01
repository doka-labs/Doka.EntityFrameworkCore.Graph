namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphHostMutationPlan
{
    /// <summary>Retains pre-Accept mapped values and actual entry identity for one finite save.</summary>
    internal sealed class EntrySnapshot
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _original;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _proposed;
        private readonly bool[] _unknown;
        private readonly bool[] _written;
        private IUpdateEntry? _entry;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal EntrySnapshot(
            IUpdateEntry entry,
            GraphHostProofEntitySelection selection,
            GraphExecutionScope execution
        )
        {
            _entry = entry;
            EntityType = entry.EntityType;
            AdjacencyBindings = selection.AdjacencyBindings;
            State = entry.EntityState;
            Properties = Array.AsReadOnly(
                selection
                    .Properties
                    .Select(property => property.Metadata)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());

            _original = new object?[Properties.Count];
            _proposed = new object?[Properties.Count];
            _written = new bool[Properties.Count];
            _unknown = new bool[Properties.Count];

            for (var index = 0; index < Properties.Count; index++)
            {
                execution.Checkpoint();
                var comparer = selection.Properties[index].SnapshotComparer;
                _original[index] = GraphHostProofValueSnapshots.Snapshot(
                    comparer,
                    entry.GetOriginalValue(Properties[index]));

                _proposed[index] = GraphHostProofValueSnapshots.Snapshot(
                    comparer,
                    entry.GetCurrentValue(Properties[index]));

                var property = Properties[index];
                _unknown[index] = entry.HasTemporaryValue(property)
                    || entry.IsStoreGenerated(property)
                    || entry.IsConceptualNull(property);

                _written[index] = State switch
                {
                    EntityState.Added => property.GetBeforeSaveBehavior() is PropertySaveBehavior.Save
                        || entry.IsStoreGenerated(property),
                    EntityState.Modified => entry.IsModified(property) || entry.IsStoreGenerated(property),
                    EntityState.Deleted => true,
                    _ => false,
                };
            }

            execution.Checkpoint();
        }

        /// <summary>Gets the actual entry only while this operation still owns its snapshot.</summary>
        internal IUpdateEntry Entry => _entry ?? throw new ObjectDisposedException(nameof(EntrySnapshot));

        /// <summary>Gets the mapped physical entity, including any actual shared-column alias.</summary>
        internal IEntityType EntityType { get; }

        /// <summary>Gets the immutable actual source aliases selected for adjacency maintenance.</summary>
        internal IReadOnlyList<GraphHostAdjacencyBinding> AdjacencyBindings { get; }

        /// <summary>Gets the state before the Host save and possible AcceptAllChanges.</summary>
        internal EntityState State { get; }

        /// <summary>Gets the immutable actual property order for both frozen value arrays.</summary>
        internal IReadOnlyList<IProperty> Properties { get; }

        /// <summary>Gets whether the actual preflight entry writes this selected component.</summary>
        internal bool IsWritten(
            IProperty property
        ) => _written[Position(property)];

        /// <summary>Gets whether this component needs output capture instead of its attempted CLR value.</summary>
        internal bool IsUnknown(
            IProperty property
        ) => _unknown[Position(property)];

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Gets a fresh comparer snapshot of an original or proposed value.</summary>
        internal object? Value(
            IProperty property,
            bool original
        )
        {
            _ = Entry;
            var index = Position(property);
            var comparer = property.GetValueComparer()

                // WHY: IReadOnlyProperty.GetValueComparer documents null when no comparer is set; the non-null
                // IProperty annotation alone does not prove a comparer at runtime.
                // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
                ?? property.GetTypeMapping()
                    .Comparer;

            return GraphHostProofValueSnapshots.Snapshot(
                comparer,
                (original
                    ? _original
                    : _proposed)[index]);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Copies frozen values for the admission owner without recapturing a live tracker entry.</summary>
        internal IReadOnlyDictionary<IProperty, object?> ExpectedValues()
        {
            var values = new Dictionary<IProperty, object?>(Properties.Count, ReferenceEqualityComparer.Instance);

            // WHY: Keep ordered index access to snapshot selected properties in their frozen coordinate order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Properties.Count; index++)
            {
                values.Add(Properties[index], Value(Properties[index], original: false));
            }

            return values;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Resolves final evidence from frozen known inputs or the exact pre-Accept output slot.</summary>
        internal object? FinalValue(
            IProperty property,
            GraphHostProofSaveAttempt attempt
        )
        {
            for (var index = 0; index < attempt.Plan.Outputs.Count; index++)
            {
                var slot = attempt.Plan.Outputs[index];

                if (ReferenceEquals(slot.Entry, Entry)
                    && ReferenceEquals(slot.Selection.Metadata, property))
                {
                    return GraphHostProofValueSnapshots.Snapshot(
                        slot.Selection.SnapshotComparer,
                        attempt.CapturedOutputs[index]);
                }
            }

            return Value(property, original: false);
        }

        internal void Release()
        {
            _entry = null;
            Array.Clear(_original);
            Array.Clear(_proposed);
        }

        private int Position(
            IProperty property
        )
        {
            for (var index = 0; index < Properties.Count; index++)
            {
                if (ReferenceEquals(Properties[index], property))
                {
                    return index;
                }
            }

            throw GraphHostProofSavePlan.Invalid("A required mapped slot was not captured by its actual entry.");
        }
    }
}
