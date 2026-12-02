namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    /// <summary>Snapshots a complete actual physical locator without inventing a graph-key identity.</summary>
    internal sealed class SourceAddress
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[]? _values;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal SourceAddress(
            GraphSourceDescriptor source,
            IReadOnlyList<object?> values
        )
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(values);
            Source = source;
            Locator = MySqlGraphSourceQuery.Locator(source);

            if (values.Count != Locator.Count)
            {
                throw new ArgumentException(
                    "A consumed source address must contain every physical locator coordinate.");
            }

            var captured = new object?[values.Count];

            for (var index = 0; index < captured.Length; index++)
            {
                captured[index] = Snapshot(Locator[index], values[index]);
            }

            _values = captured;
        }

        private SourceAddress(
            GraphSourceDescriptor source,
            MySqlGraphNativeReadDependency.RowInputs inputs
        )
        {
            Source = source;
            Locator = MySqlGraphSourceQuery.Locator(source);
            NativeInputs = inputs;

            if (inputs.Count != Locator.Count)
            {
                throw Invariant("A genuine source address lost its complete native primary key.");
            }
        }

        internal GraphSourceDescriptor Source { get; }
        internal IReadOnlyList<IProperty> Locator { get; }
        internal MySqlGraphNativeReadDependency.RowInputs? NativeInputs { get; }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal IReadOnlyList<object?> Values
        {
            get
            {
                var captured = _values
                    ?? throw Invariant("A native source address does not grant decoded locator values.");

                var copy = new object?[captured.Length];

                for (var index = 0; index < copy.Length; index++)
                {
                    copy[index] = Snapshot(Locator[index], captured[index]);
                }

                return Array.AsReadOnly(copy);
            }
        }

        /// <summary>Borrows every native PK coordinate from this exact genuine source row and binding.</summary>
        internal static SourceAddress FromNative(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOrdinarySourceRead.Page page,
            int row
        ) => new(page.Source, MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, page, row));

        /// <summary>Intersects the ordinary EF population with its complete borrowed native PK point.</summary>
        internal IQueryable NativeRoot(
            GraphBinding binding,
            IQueryable ordinary
        )
        {
            var inputs = NativeInputs ?? throw Invariant("The source address has no genuine native input owner.");
            var uses = Locator
                .Select((property, index) => (index, property))
                .ToArray();

            return MySqlGraphSourceQuery.NativeInputRoot(inputs.Frame, binding, Source, ordinary, inputs, uses);
        }
    }
}
