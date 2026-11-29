namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Borrows only genuine native row, point and observed-relation producer lifetimes.</summary>
internal readonly struct MySqlGraphNativeReadDependency
{
    // WHY: One closed owner reference keeps new borrowed variants from widening every native row's token.
    private readonly object? _owner;

    /// <summary>Identifies only the actual borrowed observed-population capability.</summary>
    internal MySqlGraphObservedRelation.ObservedQueryInputs? ObservedInputs => _owner
        as MySqlGraphObservedRelation.ObservedQueryInputs;

    private MySqlGraphNativeReadDependency(
        MySqlGraphDirectQuery.PointRelation points
    )
    {
        _owner = points;
    }

    private MySqlGraphNativeReadDependency(
        RowInputs row
    )
    {
        _owner = row;
    }

    private MySqlGraphNativeReadDependency(
        MySqlGraphWriteProtection.ObservedCopy copy
    )
    {
        _owner = copy;
    }

    private MySqlGraphNativeReadDependency(
        MySqlGraphObservedRelation.ObservedQueryInputs inputs
    )
    {
        _owner = inputs;
    }

    internal MySqlGraphMutationScope Frame => _owner switch
    {
        MySqlGraphDirectQuery.PointRelation points => points.Frame,
        RowInputs row => row.Frame,
        MySqlGraphWriteProtection.ObservedCopy copy => copy.Frame,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs => inputs.Frame,
        _ => throw Invariant("An authoritative typed read requires its genuine dependency owner."),
    };

    /// <summary>Wraps the same published point owner without allocation or additional retained state.</summary>
    internal static MySqlGraphNativeReadDependency FromPoints(
        MySqlGraphDirectQuery.PointRelation points
    )
    {
        points.RequireCurrent(points.Frame, points.Definition);

        return new MySqlGraphNativeReadDependency(points);
    }

    /// <summary>Borrows the exact closed observed-copy envelope without conferring effect permission.</summary>
    internal static MySqlGraphNativeReadDependency FromObservedCopy(
        MySqlGraphWriteProtection.ObservedCopy copy
    )
    {
        copy.RequireCurrent();

        return new MySqlGraphNativeReadDependency(copy);
    }

    /// <summary>Borrows the actual published populations and their original owner or private-row input.</summary>
    internal static MySqlGraphNativeReadDependency FromObservedInputs(
        MySqlGraphObservedRelation.ObservedQueryInputs inputs
    )
    {
        inputs.RequireCurrent();

        return new MySqlGraphNativeReadDependency(inputs);
    }

    /// <summary>Derives private-row operands only through their actual protected native schema relations.</summary>
    internal static RowInputs ObservePrivateRow(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphPhysicalSource.Page page,
        int row,
        IReadOnlyList<MySqlGraphNativeColumnFacts.Relation> relations
    ) => RowInputs.FromPrivate(frame, binding, page, row, relations);

    /// <summary>Derives the complete original source primary key from one genuine ordinary native row.</summary>
    internal static RowInputs ObserveSourceRow(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphOrdinarySourceRead.Page page,
        int row
    ) => RowInputs.FromSource(frame, binding, page, row);

    /// <summary>Borrows a physical parent's complete native PK without asserting logical source
    /// participation.</summary>
    internal static RowInputs ObservePhysicalParentRow(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor parent,
        MySqlGraphPhysicalSource.Page page,
        int row
    ) => RowInputs.FromPhysicalParent(frame, binding, parent, page, row);

    internal void RequireCurrent()
    {
        switch (_owner)
        {
            case MySqlGraphDirectQuery.PointRelation points:
                points.RequireCurrent(points.Frame, points.Definition);

                break;
            case RowInputs row:
                row.RequireCurrent();

                break;
            case MySqlGraphWriteProtection.ObservedCopy copy:
                copy.RequireCurrent();

                break;
            case MySqlGraphObservedRelation.ObservedQueryInputs inputs:
                inputs.RequireCurrent();

                break;
            case null:
                break;
            default:
                throw Invariant("The native read dependency has no recognized actual owner.");
        }
    }

    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition
    )
    {
        switch (_owner)
        {
            case MySqlGraphDirectQuery.PointRelation points:
                points.RequireCurrent(frame, definition);

                break;
            case RowInputs row:
                row.RequireCurrent(frame, definition);

                break;
            case MySqlGraphWriteProtection.ObservedCopy copy:
                if (!ReferenceEquals(copy.Frame, frame)
                    || !ReferenceEquals(copy.Definition, definition))
                {
                    throw Invariant("The observed copy belongs to another actual frame or graph definition.");
                }

                copy.RequireCurrent();

                break;
            case MySqlGraphObservedRelation.ObservedQueryInputs inputs:
                inputs.RequireCurrent(frame, definition);

                break;
            case null:
                break;
            default:
                throw Invariant("The native read dependency has no recognized actual owner.");
        }
    }

    internal void RequireQueryProvider(
        IQueryProvider provider
    )
    {
        if (_owner is MySqlGraphObservedRelation.ObservedQueryInputs inputs)
        {
            inputs.RequireQueryProvider(provider);

            return;
        }

        RequireCurrent();
        var expected = _owner is MySqlGraphDirectQuery.PointRelation points
            ? points.Query.Provider
            : Frame.Lease.Context.GetService<IAsyncQueryProvider>();

        if (!ReferenceEquals(provider, expected))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The authoritative typed projection belongs to another actual EF query provider.");
        }
    }

    /// <summary>Retains opaque row inputs while borrowing their original page, range and native relations.</summary>
    internal sealed class RowInputs
    {
        private readonly GraphBinding _binding;
        private readonly MySqlGraphPhysicalSource.ProviderOperand[] _operands;
        private readonly MySqlGraphNativeLocator? _physicalLocator;
        private readonly GraphSourceDescriptor? _physicalParent;
        private readonly MySqlGraphPhysicalSource.Page? _privatePage;
        private readonly int _row;
        private readonly MySqlGraphOrdinarySourceRead.Page? _sourcePage;

        private RowInputs(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphPhysicalSource.Page page,
            int row,
            MySqlGraphPhysicalSource.ProviderOperand[] operands
        )
        {
            Frame = frame;
            _binding = binding;
            _privatePage = page;
            _row = row;
            _operands = operands;
        }

        private RowInputs(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor parent,
            MySqlGraphPhysicalSource.Page page,
            int row,
            MySqlGraphNativeLocator locator,
            MySqlGraphPhysicalSource.ProviderOperand[] operands
        ) : this(frame, binding, page, row, operands)
        {
            _physicalParent = parent;
            _physicalLocator = locator;
        }

        private RowInputs(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOrdinarySourceRead.Page page,
            int row,
            MySqlGraphPhysicalSource.ProviderOperand[] operands
        )
        {
            Frame = frame;
            _binding = binding;
            _sourcePage = page;
            _row = row;
            _operands = operands;
        }

        internal MySqlGraphMutationScope Frame { get; }

        internal int Count
        {
            get
            {
                RequireCurrent();

                return _operands.Length;
            }
        }

        internal MySqlGraphNativeReadDependency Dependency
        {
            get
            {
                RequireCurrent();

                return new MySqlGraphNativeReadDependency(this);
            }
        }

        internal MySqlGraphPhysicalSource.ProviderOperand Operand(
            int index
        )
        {
            RequireCurrent();
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _operands.Length);

            return _operands[index];
        }

        /// <summary>Checks the same whole genuine source page before sharing one bounded batch dependency.</summary>
        internal void RequireSameSourcePage(
            RowInputs other
        )
        {
            RequireCurrent();
            other.RequireCurrent();

            if (_sourcePage is null
                || other._sourcePage is null
                || !ReferenceEquals(_sourcePage, other._sourcePage)
                || !ReferenceEquals(_sourcePage.Source, other._sourcePage.Source)
                || !ReferenceEquals(_binding, other._binding)
                || !ReferenceEquals(Frame, other.Frame))
            {
                throw Invariant("A native source-row batch requires one actual borrowed page and binding.");
            }
        }

        internal static RowInputs FromPrivate(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphPhysicalSource.Page page,
            int row,
            IReadOnlyList<MySqlGraphNativeColumnFacts.Relation> relations
        )
        {
            RequireBinding(frame, binding);
            page.RequireOwner(page.Range, frame);
            RequireRow(row, page.Count);
            var operands = new MySqlGraphPhysicalSource.ProviderOperand[relations.Count];

            for (var index = 0; index < operands.Length; index++)
            {
                var relation = relations[index];
                relation.RequireCurrent(frame, relation.Origin, relation.Destination);

                if (binding.Descriptor.Sources.All(source => source
                    .Metadata
                    .GetProperties()
                    .All(property => !ReferenceEquals(property, relation.Destination))))
                {
                    throw Invariant("The private native row relation targets another selected graph definition.");
                }

                operands[index] = page
                    .ReadProviderOperand(row, relation.Origin)
                    .Relate(frame, relation);
            }

            var result = new RowInputs(frame, binding, page, row, operands);
            result.RequireCurrent();

            return result;
        }

        internal static RowInputs FromSource(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOrdinarySourceRead.Page page,
            int row
        )
        {
            RequireBinding(frame, binding);
            page.RequireCurrent(frame, page.Source);
            RequireRow(row, page.Count);

            if (binding.Descriptor.Sources.All(source => !ReferenceEquals(source, page.Source)))
            {
                throw Invariant("The genuine native source row belongs to another selected graph definition.");
            }

            var primary = page.Source.Metadata.FindPrimaryKey()
                ?? throw Invariant("The genuine native source row requires its complete mapped primary key.");

            var operands = new MySqlGraphPhysicalSource.ProviderOperand[primary.Properties.Count];

            for (var index = 0; index < operands.Length; index++)
            {
                operands[index] = page.ProviderOperand(row, primary.Properties[index]);

                if (operands[index]
                    .IsNull(frame))
                {
                    throw Invariant("The genuine native source primary key cannot contain NULL.");
                }
            }

            var result = new RowInputs(frame, binding, page, row, operands);
            result.RequireCurrent();

            return result;
        }

        /// <summary>Borrows only the actual protected parent's complete physical primary-key coordinates.</summary>
        internal static RowInputs FromPhysicalParent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor parent,
            MySqlGraphPhysicalSource.Page page,
            int row
        )
        {
            RequireBinding(frame, binding);
            var locator = RequirePhysicalParent(frame, binding, parent, page);
            RequireRow(row, page.Count);
            var primary = parent.Metadata.FindPrimaryKey()
                ?? throw Invariant("A physical parent input requires its complete actual primary key.");

            var operands = new MySqlGraphPhysicalSource.ProviderOperand[primary.Properties.Count];

            for (var index = 0; index < operands.Length; index++)
            {
                operands[index] = page.ReadProviderOperand(row, primary.Properties[index]);

                if (operands[index]
                    .IsNull(frame))
                {
                    throw Invariant("An actual native physical parent primary key cannot contain NULL.");
                }
            }

            var result = new RowInputs(
                frame,
                binding,
                parent,
                page,
                row,
                locator,
                operands);

            result.RequireCurrent();

            return result;
        }

        internal void RequireCurrent()
        {
            RequireBinding(Frame, _binding);

            if (_privatePage is { } privatePage)
            {
                privatePage.RequireOwner(privatePage.Range, Frame);
                RequireRow(_row, privatePage.Count);

                if (_physicalParent is { } parent
                    && !ReferenceEquals(_physicalLocator, RequirePhysicalParent(Frame, _binding, parent, privatePage)))
                {
                    throw Invariant("The physical parent row lost its original acquired locator certificate.");
                }
            }
            else if (_sourcePage is { } sourcePage)
            {
                sourcePage.RequireCurrent(Frame, sourcePage.Source);
                RequireRow(_row, sourcePage.Count);
            }
            else
            {
                throw Invariant("The native dependency row has no genuine borrowed page.");
            }

            foreach (var operand in _operands)
            {
                operand.RequireCurrent(Frame);
            }
        }

        internal void RequireCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition

            // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Global
        )
        {
            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(definition, _binding.Descriptor))
            {
                throw Invariant("The borrowed native row belongs to another actual frame or graph definition.");
            }

            RequireCurrent();
        }

        private static MySqlGraphNativeLocator RequirePhysicalParent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor parent,
            MySqlGraphPhysicalSource.Page page
        )
        {
            page.RequireOwner(page.Range, frame);

            if (binding.Descriptor.Sources.All(source => !ReferenceEquals(source, parent))
                || !ReferenceEquals(page.Range.Table.Metadata, parent.Metadata))
            {
                throw Invariant("The physical parent row requires its exact declared source and entity metadata.");
            }

            // WHY: Physical PK borrowing retains the original range receipt without acquiring source membership.
            return page.Range.RequireLocator(frame, parent.Metadata);
        }

        private static void RequireBinding(
            MySqlGraphMutationScope frame,
            GraphBinding binding
        )
        {
            frame.Validate(CancellationToken.None);

            if (ReferenceEquals(binding, frame.Binding))
            {
                binding.Validate();
            }
            else
            {
                frame.RequireHostBinding(binding);
            }

            if (!ReferenceEquals(binding.Context, frame.Lease.Context))
            {
                throw Invariant("The native row dependency requires its actual borrowed EF context.");
            }
        }

        private static void RequireRow(
            int row,
            int count
        )
        {
            if ((uint)row >= (uint)count)
            {
                throw Invariant("The native dependency requires an actual retained source-row ordinal.");
            }
        }
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
