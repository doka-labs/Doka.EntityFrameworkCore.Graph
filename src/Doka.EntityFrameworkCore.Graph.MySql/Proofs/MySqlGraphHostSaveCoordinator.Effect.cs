namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Verifies selected effects and actual native subtype populations on one physical row.</summary>
    private sealed partial class Effect : IDisposable
    {
        private readonly IReadOnlyList<GraphHostReadDomainBinding> _bindings;
        private readonly Intrinsic?[] _intrinsic;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly Dictionary<IProperty, int> _positions;
        private readonly IProperty[] _projection;
        private readonly bool[] _requiresAdvance;
        private readonly long _reserved;
        private readonly MySqlGraphMutationScope _scope;
        private readonly MySqlGraphMutationTable _table;
        private NativeRow? _after;
        private NativeRow? _before;
        private bool _disposed;
        private bool _verified;

        internal Effect(
            GraphHostMutationPlan.EntrySnapshot entry,
            MySqlGraphMutationScope scope,
            IReadOnlyList<GraphHostReadDomainBinding> bindings
        )
        {
            Entry = entry;
            _scope = scope;
            _bindings = bindings;
            MySqlGraphWriterSourceQuery.ValidatePhysicalShape(entry.EntityType);
            _table = new MySqlGraphMutationTable(
                entry.EntityType,
                scope.Lease.Context.GetService<ISqlGenerationHelper>());

            _locator = entry.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("A selected Host effect has no complete actual physical locator.");

            _reserved = checked((long)_locator.Count + entry.Properties.Count + 2L * bindings.Count);
            scope.Execution.Retain(_reserved);

            try
            {
                _projection = _locator
                    .Concat(entry.Properties.Where(entry.IsWritten))
                    .Distinct()

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();

                _positions = _projection
                    .Select((property, position) => (property, position))
                    .ToDictionary(pair => pair.property, pair => pair.position);

                _intrinsic = new Intrinsic?[bindings.Count];
                _requiresAdvance = new bool[bindings.Count];

                for (var index = 0; index < bindings.Count; index++)
                {
                    var declared = bindings[index].Source?.Metadata ?? bindings[index].Dependency.Metadata;

                    // WHY: True shared-row aliases have different EF roots and retain their
                    // obligation. Only intrinsic same-hierarchy populations can be excluded here.
                    if (ReferenceEquals(declared.GetRootType(), entry.EntityType.GetRootType())
                        && entry.EntityType.FindDiscriminatorProperty() is { } column
                        && declared.FindDiscriminatorProperty() is { } expected)
                    {
                        _intrinsic[index] = new Intrinsic(
                            column,
                            expected,
                            declared
                                .GetDerivedTypesInclusive()
                                .Where(type => !type.ClrType.IsAbstract)
                                .Select(type =>
                                    MySqlGraphProjection.Snapshot(expected, type.GetDiscriminatorValue()))
                                .ToArray());
                    }
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        scope.Boundary,
                        scope.Execution,
                        _reserved,
                        primary));

                throw;
            }
        }

        private GraphHostMutationPlan.EntrySnapshot Entry { get; }

        /// <summary>Gets whether actual subtype exclusion must precede proof-owner classification.</summary>
        internal bool RequiresEarlyBefore => _intrinsic.Any(value => value is not null);

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Exception? failure = null;
            DisposeOwner(_after);
            DisposeOwner(_before);
            failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, _reserved, failure);
            GraphReadCleanup.Throw(failure);

            return;

            void DisposeOwner(
                IDisposable? owner
            )
            {
                try
                {
                    owner?.Dispose();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(_scope.Boundary, failure, cleanup);
                }
            }
        }

        private sealed record Intrinsic(
            IProperty Column,
            IProperty Expected,
            IReadOnlyList<object?> Values
        );

        private readonly record struct Group(
            int Start,
            int Count,
            bool Unconditional = false
        );
    }
}
