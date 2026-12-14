namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPhysicalSource
{
    /// <summary>Transports one genuine observed scalar without granting logical participation or proof.</summary>
    internal sealed class ProviderOperand
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly bool _isNullable;
        private readonly RelationalTypeMapping _mapping;
        private readonly MySqlGraphNativeColumnFacts.ProtectedColumns? _ordinaryColumns;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? _ordinaryCurrentView;
        private readonly MySqlGraphNativeReadDependency _ordinaryDependency;
        private readonly MySqlGraphOrdinarySourceRead.Page? _ordinaryPage;
        private readonly GraphSourceDescriptor? _ordinarySource;
        private readonly MySqlGraphObservedRelation? _ordinaryStage;
        private readonly Page? _page;
        private readonly Range? _range;
        private readonly ProviderOperand? _relatedOrigin;
        private readonly MySqlGraphNativeColumnFacts.Relation? _relation;

        private readonly int _row;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object? _value;

        private ProviderOperand(
            Page page,
            int row,
            IProperty property
        )
        {
            var observed = page.ProviderValue(row, property);
            _range = page.Range;
            _frame = page.Frame;
            _page = page;
            _row = row;
            _mapping = observed.Mapping;
            _isNullable = property.IsNullable;
            Property = property;
        }

        private ProviderOperand(
            MySqlGraphOrdinarySourceRead.Page page,
            int row,
            IProperty property
        )
        {
            var observed = page.ProviderValue(row, property);
            _frame = page.Frame;
            _ordinaryPage = page;
            _ordinarySource = page.Source;
            _ordinaryDependency = page.Dependency;
            _ordinaryColumns = page.SourceColumns;
            _ordinaryCurrentView = page.CurrentView;
            _ordinaryStage = page.ObservedRelation;

            if (_ordinaryStage is { } stage)
            {
                if (!ReferenceEquals(page.StageDomains, stage.Domains))
                {
                    throw Invariant("The copied native operand lost its actual stage field certificate.");
                }
            }

            _mapping = observed.Mapping;
            _isNullable = observed.IsNullable;
            _value = observed.Value;
            Property = property;
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private ProviderOperand(
            ProviderOperand original,
            object? value
        )
        {
            _range = original._range;
            _frame = original._frame;
            _mapping = original._mapping;
            _ordinarySource = original._ordinarySource;
            _ordinaryDependency = original._ordinaryDependency;
            _ordinaryColumns = original._ordinaryColumns;
            _ordinaryCurrentView = original._ordinaryCurrentView;
            _ordinaryStage = original._ordinaryStage;
            _relatedOrigin = original._relatedOrigin;
            _relation = original._relation;
            _isNullable = original._isNullable;
            Property = original.Property;
            _value = value;
        }

        private ProviderOperand(
            ProviderOperand original,
            MySqlGraphNativeColumnFacts.Relation relation
        )
        {
            _frame = original._frame;
            _relatedOrigin = original;
            _relation = relation;
            Property = relation.Destination;
            _mapping = original._mapping;
            _isNullable = original._isNullable;
            _value = MySqlGraphNativeParameter.SnapshotNative(original._value);
        }

        /// <summary>Gets the exact mapped coordinate authorized for this observed native scalar.</summary>
        internal IProperty Property { get; }

        internal static ProviderOperand Observe(
            Page page,
            int row,
            IProperty property
        ) => new(page, row, property);

        internal static ProviderOperand Observe(
            MySqlGraphOrdinarySourceRead.Page page,
            int row,
            IProperty property
        ) => new(page, row, property);

        internal void RequireCurrent(
            MySqlGraphMutationScope frame
        )
        {
            if (!ReferenceEquals(frame, _frame))
            {
                throw Invariant("The observed native scalar belongs to another actual mutation frame.");
            }

            if (_relatedOrigin is { } origin
                && _relation is { } relation)
            {
                origin.RequireCurrent(frame);
                relation.RequireCurrent(frame, origin.Property, Property);

                return;
            }

            if (_range is { } range)
            {
                range.RequireCurrent(frame);
                _page?.RequireOwner(range, frame);
            }
            else if (_ordinaryPage is { } page
                && _ordinarySource is { } source)
            {
                page.RequireCurrent(frame, source);
            }
            else if (_ordinarySource is { } detachedSource
                && ReferenceEquals(detachedSource.Metadata.Model, frame.Lease.Context.Model))
            {
                frame.Validate(CancellationToken.None);
                _ordinaryDependency.RequireCurrent();
                _ordinaryColumns?.RequireCurrent(frame);
                _ordinaryCurrentView?.RequireCurrent(frame, _ordinaryCurrentView.Definition, detachedSource);

                if (_ordinaryStage is { } stage)
                {
                    stage.RequireCurrent(frame, stage.Binding.Descriptor);

                    if (!ReferenceEquals(stage.Layout.Source, detachedSource))
                    {
                        throw Invariant("The copied native operand belongs to another stage or source domain.");
                    }

                    IProperty? carrier = null;

                    // WHY: Find this property's copied carrier in the captured stage layout before checking its native
                    // evidence.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var fieldIndex = 0; fieldIndex < stage.Layout.Fields.Count; fieldIndex++)
                    {
                        var field = stage.Layout.Fields[fieldIndex];

                        if (ReferenceEquals(field.Origin, Property))
                        {
                            carrier = field.Carrier;

                            break;
                        }
                    }

                    if (carrier is null)
                    {
                        throw Invariant("The copied native operand has no certified source field.");
                    }

                    // WHY: The published owner retains the same immutable stage domains and table after page disposal.
                    var domains = stage.Domains;
                    _ = domains.RequireField(frame, stage.Binding, domains.Table, stage.Layout, Property, carrier);
                }
            }
            else
            {
                throw Invariant("The native scalar has no genuine current source owner.");
            }
        }

        /// <summary>Reports only this genuine current operand's observed native NULL state.</summary>
        internal bool IsNull(
            MySqlGraphMutationScope frame
        )
        {
            RequireCurrent(frame);

            return (_page is null
                ? _value
                : _page.ProviderValue(_row, Property)
                    .Value) is null;
        }

        /// <summary>Transports a native scalar only through a controlled protected schema relation.</summary>
        internal ProviderOperand Relate(
            MySqlGraphMutationScope frame,
            MySqlGraphNativeColumnFacts.Relation relation
        )
        {
            RequireCurrent(frame);
            relation.RequireCurrent(frame, Property, relation.Destination);

            if (!ReferenceEquals(Property, relation.Origin)
                || (IsNull(frame) && !relation.DestinationNullable))
            {
                throw Unsupported("The protected native relation does not authorize this observed scalar.");
            }

            var observed = Snapshot(frame);

            return new ProviderOperand(observed, relation);
        }

        internal ProviderOperand Snapshot(
            MySqlGraphMutationScope frame
        )
        {
            RequireCurrent(frame);
            var value = _page is null
                ? _value
                : _page.ProviderValue(_row, Property)
                    .Value;

            return new ProviderOperand(
                this,
                _ordinarySource is not null || _relation is not null
                    ? MySqlGraphNativeParameter.SnapshotNative(value)
                    : GraphHostProofValueSnapshots.Snapshot(_mapping.ProviderValueComparer, value));
        }

        internal MySqlGraphParameter Parameter(
            IProperty destination,
            string name
        )
        {
            RequireCurrent(_frame);

            if (!ReferenceEquals(Property, destination))
            {
                throw Unsupported("A raw point operand requires its exact observed mapped property.");
            }

            var value = _page is null
                ? _value
                : _page.ProviderValue(_row, Property)
                    .Value;

            if (value is float)
            {
                return MySqlGraphParameter.ForComparison(name, _mapping, value, _isNullable, native: true);
            }

            if (_ordinarySource is not null
                || _relation is not null)
            {
                return MySqlGraphCommand.NativeParameter(name, _mapping, value, _isNullable);
            }

            return new MySqlGraphParameter(
                name,
                _mapping,
                GraphHostProofValueSnapshots.Snapshot(_mapping.ProviderValueComparer, value),
                _isNullable);
        }
    }
}
