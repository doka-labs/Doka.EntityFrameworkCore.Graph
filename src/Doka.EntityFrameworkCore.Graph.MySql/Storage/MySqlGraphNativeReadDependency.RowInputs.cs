namespace Doka.EntityFrameworkCore.Graph.MySql;

internal readonly partial struct MySqlGraphNativeReadDependency
{
    /// <summary>Retains opaque row inputs while borrowing their original page, range and native relations.</summary>
    internal sealed class RowInputs
    {
        private readonly GraphBinding _binding;
        private readonly MySqlGraphPhysicalSource.ProviderOperand[] _operands;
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

        internal void RequireCurrent()
        {
            RequireBinding(Frame, _binding);

            if (_privatePage is { } privatePage)
            {
                privatePage.RequireOwner(privatePage.Range, Frame);
                RequireRow(_row, privatePage.Count);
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
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope frame,

            // WHY: The definition is only checked against the borrowed row's own graph definition.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphModelDescriptor definition
        )
        {
            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(definition, _binding.Descriptor))
            {
                throw Invariant("The borrowed native row belongs to another actual frame or graph definition.");
            }

            RequireCurrent();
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
}
