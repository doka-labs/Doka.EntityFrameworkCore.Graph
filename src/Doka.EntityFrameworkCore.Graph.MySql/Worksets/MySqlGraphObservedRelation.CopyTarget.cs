namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphObservedRelation
{
    /// <summary>Borrows exactly one observed page and one pending qualified operation-local destination.</summary>
    internal sealed class CopyTarget
    {
        private readonly MySqlGraphObservedRelation _owner;
        private int? _originalCount;

        internal CopyTarget(
            MySqlGraphObservedRelation owner,
            MySqlGraphWriteProtection.CurrentPage page,
            long first
        )
        {
            _owner = owner;
            Page = page;
            FirstSequence = first;
            PageCount = page.Count;
        }

        private MySqlGraphMutationScope Frame => _owner.Frame;
        private GraphBinding Binding => _owner.Binding;
        private MySqlGraphWriteProtection.CurrentPage Page { get; }
        internal MySqlGraphWriteProtection.CanonicalPrincipalRead Purpose => _owner.Purpose;
        private GraphObservedRelationLayout Layout => _owner.Layout;
        private GraphSourceDescriptor Source => Layout.Source;
        internal IReadOnlyList<GraphWorksetDescriptor.AddressField> Fields => Layout.Fields;
        internal MySqlGraphObservedTable Table => _owner._domains!.Table;
        internal Guid OperationId => _owner.OperationId;
        internal IProperty OperationProperty => _owner._installed?.Storage.RowOperationId ?? Layout.OperationId;
        internal IProperty SequenceProperty => _owner._installed?.Storage.RowSequence ?? Layout.Sequence;
        internal long FirstSequence { get; }
        private int PageCount { get; }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphWriteProtection.CurrentPage page
        )
        {
            _owner.RequireBuilding();

            if (_owner._published
                || !ReferenceEquals(_owner._pending, this)
                || !ReferenceEquals(frame, Frame)
                || !ReferenceEquals(binding, Binding)
                || !ReferenceEquals(page, Page)
                || page.Count != PageCount)
            {
                throw Invalid("The observed copy target belongs to another page, role, binding or copy phase.");
            }

            Page.NativePage.RequireCurrent(frame, Source);
            Page.RequireCanonicalPurpose(Purpose);
            Table.RequireCurrent(frame, binding);
        }

        /// <summary>Records only the original native receipt, even when the forward token just expired.</summary>
        internal void Complete(
            int originalNativeCount
        )
        {
            if (_originalCount is not null
                || !ReferenceEquals(_owner._pending, this))
            {
                throw Invalid("The observed copy already has a native completion or lost its pending owner.");
            }

            _originalCount = originalNativeCount;
        }

        internal void Finish(
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(Frame, Binding, Page);
            Frame.Validate(cancellationToken);

            if (_originalCount != PageCount)
            {
                throw Invalid("The observed page copy did not insert its exact genuine physical row count.");
            }

            _owner._count = checked(_owner._count + PageCount);
            _owner._pending = null;
            Frame.Execution.Release(1);
        }
    }
}
