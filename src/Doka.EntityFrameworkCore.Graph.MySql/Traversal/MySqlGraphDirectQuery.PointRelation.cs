namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectQuery
{
    /// <summary>Owns native point parameters and borrows exactly one genuine source page.</summary>
    internal sealed class PointRelation : IDisposable
    {
        private readonly IQueryable _addresses;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? _currentView;
        private readonly MySqlGraphNativeReadDependency _dependency;
        private readonly IReadOnlyList<GraphWorksetDescriptor.AddressField> _fields;

        private readonly MySqlGraphOrdinarySourceRead.Page _page;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object[] _parameters;
        private readonly long _retained;
        private readonly IProperty _sequence;
        private IQueryable? _query;
        private bool _validated;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal PointRelation(
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition,
            GraphSourceDescriptor source,
            MySqlGraphOrdinarySourceRead.Page page,
            IQueryable ordinaryRoot,
            IQueryable addresses,
            IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
            IProperty sequence,
            object[] parameters,
            long retained,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView
        )
        {
            Frame = frame;
            Definition = definition;
            Source = source;
            _dependency = dependency;
            _currentView = currentView;
            _page = page;
            _addresses = addresses;
            _fields = fields;
            _sequence = sequence;
            _parameters = parameters;
            _retained = retained;
            var original = Expression.Parameter(ordinaryRoot.ElementType, "pointSource");
            var address = Expression.Parameter(addresses.ElementType, "pointAddress");
            _query = MySqlGraphSourceQuery.Where(
                ordinaryRoot,
                Expression.Lambda(
                    MySqlGraphSourceQuery.Any(
                        addresses,
                        Expression.Lambda(
                            Match(source, fields, original, address),
                            address)),
                    original));
        }

        internal MySqlGraphMutationScope Frame { get; }

        internal GraphModelDescriptor Definition { get; }

        private GraphSourceDescriptor Source { get; }

        internal int ExpectedCount => _page.Count;
        internal string SequenceName => _sequence.Name;

        /// <summary>Gets full ordinary membership restricted by the already validated native point relation.</summary>
        internal IQueryable Query
        {
            get
            {
                RequirePublished();

                return _query!;
            }
        }

        /// <summary>Releases point snapshots independently of the borrowed native and typed page owners.</summary>
        public void Dispose()
        {
            if (_query is null)
            {
                return;
            }

            _query = null;
            Array.Clear(_parameters);
            Frame.Execution.Release(_retained);
        }

        /// <summary>Prepares only the bounded operational sequence for the original native reader.</summary>
        internal DbCommand CreateValidationCommand()
        {
            RequireCurrent();
            var address = Expression.Parameter(_addresses.ElementType, "pointSequence");
            var ordered = MySqlGraphSourceQuery.Ordered(_addresses, [_sequence]);
            var selected = MySqlGraphSourceQuery.Select<long>(
                ordered,
                Expression.Lambda(
                    MySqlGraphProjection.Property(address, _sequence),
                    address));

            return selected
                .Take(checked(_page.Count + 1))
                .CreateDbCommand();
        }

        internal async Task ValidateAsync(
            CancellationToken cancellationToken
        )
        {
            await MySqlGraphOrdinarySourceRead
                .ValidatePointsAsync(this, cancellationToken)
                .ConfigureAwait(false);

            RequireCurrent();
            _validated = true;
            var original = Expression.Parameter(_query!.ElementType, "validatedPoint");
            _query = MySqlGraphSourceQuery.Ordered(_query, Expression.Lambda(Ordinal(original), original));
        }

        /// <summary>Projects the unique bounded ordinal without re-encoding any observed model value.</summary>
        internal Expression Ordinal(
            Expression original
        )
        {
            RequirePublished();

            if (original.Type != Source.Metadata.ClrType)
            {
                throw Invalid("A native page ordinal requires its actual source row type.");
            }

            var address = Expression.Parameter(_addresses.ElementType, "ordinalAddress");
            var matched = MySqlGraphSourceQuery.Where(
                _addresses,
                Expression.Lambda(
                    Match(Source, _fields, original, address),
                    address));

            return Expression.Convert(
                MySqlGraphSourceQuery.First(
                    matched,
                    Expression.Lambda(
                        MySqlGraphProjection.Property(address, _sequence),
                        address)),
                typeof(int));
        }

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_query is null, this);
            _page.RequireCurrent(Frame, Source);
            _dependency.RequireCurrent(Frame, Definition);
            _currentView?.RequireCurrent(Frame, Definition, Source);
        }

        /// <summary>Requires a published point origin from this exact live frame and selected definition.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition
        )
        {
            RequirePublished();

            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(definition, Definition))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A point dependency requires its actual current frame and selected model definition.");
            }
        }

        private void RequirePublished()
        {
            RequireCurrent();

            if (!_validated)
            {
                throw Invalid("A native point relation must be validated before ordinary projection.");
            }
        }
    }
}
