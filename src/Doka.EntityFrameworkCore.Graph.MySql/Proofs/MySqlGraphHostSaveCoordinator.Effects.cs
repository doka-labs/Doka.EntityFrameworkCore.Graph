namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Verifies selected effects and actual native subtype populations on one physical row.</summary>
    private sealed class Effect : IDisposable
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

        internal bool RequiresAdvance(
            GraphHostReadDomainBinding binding
        )
        {
            RequireVerified();

            return _requiresAdvance[Position(binding)];
        }

        /// <summary>Allows only a genuine before-inapplicable intrinsic candidate to borrow owner absence.</summary>
        internal bool CanExcludeMissingOwner(
            GraphHostReadDomainBinding binding
        )
        {
            var index = Position(binding);
            var before = _before ?? throw Invariant("The native before population has not been observed.");
            before.RequireCurrent();

            return _intrinsic[index] is not null
                && !before.Applies(index)

                // WHY: Keep the existing bound reader predicate instead of introducing a negating callback wrapper.
                // ReSharper disable once SimplifyLinqExpressionUseAll
                && !_locator.Any(Entry.IsUnknown);
        }

        /// <summary>Rejects an actual after population whose proof owner was genuinely absent before saving.</summary>
        internal void ValidateExcluded(
            GraphHostReadDomainBinding binding
        )
        {
            RequireVerified();

            if (!CanExcludeMissingOwner(binding)
                || _after!.Applies(Position(binding)))
            {
                throw Invariant("The actual Host effect entered a subtype whose required proof owner is absent.");
            }
        }

        internal async ValueTask ObserveBeforeAsync(
            CancellationToken cancellationToken
        )
        {
            if (_before is not null)
            {
                throw Invariant("The actual native before population cannot be replaced.");
            }

            List<MySqlGraphNativeProtectionRead.Comparison> comparisons = [];
            var types = AddIntrinsic(comparisons);
            _before = await ReadAsync(
                    Address(null, original: true),
                    _projection,
                    comparisons,
                    types,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        internal async ValueTask VerifyAfterAsync(
            GraphHostProofSaveAttempt attempt,
            CancellationToken cancellationToken
        )
        {
            var before = _before ?? throw Invariant("The actual native before population is missing.");
            before.RequireCurrent();
            var removed = Entry.State is EntityState.Deleted;
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons = [];
            var expected = removed
                ? default
                : AddValues(Values(attempt), comparisons);

            var unchanged = new Group[_bindings.Count];

            if (before.Exists
                && Entry.State is EntityState.Modified)
            {
                for (var index = 0; index < _bindings.Count; index++)
                {
                    var values = new Dictionary<IProperty, object?>();
                    var properties = _bindings[index].SelectedWriteProperties;

                    // WHY: VerifyAfterAsync appends properties entries directly in their existing traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var position = 0; position < properties.Count; position++)
                    {
                        var property = properties[position];

                        if (Entry.IsWritten(property))
                        {
                            values.Add(property, before.Value(_positions[property], property));
                        }
                    }

                    unchanged[index] = AddValues(values, comparisons);
                }
            }

            var types = AddIntrinsic(comparisons);
            _after = await ReadAsync(
                    Address(
                        removed
                            ? null
                            : attempt,
                        original: removed),
                    _locator,
                    comparisons,
                    types,
                    cancellationToken)
                .ConfigureAwait(false);

            if (removed
                ? _after.Exists
                : !_after.Exists || !_after.All(expected))
            {
                throw Invariant("The actual Host save did not persist its closed selected mapped effect.");
            }

            for (var index = 0; index < _bindings.Count; index++)
            {
                var changed = Entry.State switch
                {
                    EntityState.Added => _after.Exists,
                    EntityState.Deleted => before.Exists,
                    _ => !before.Exists || !_after.All(unchanged[index]),
                };

                _requiresAdvance[index] = changed && (before.Applies(index) || _after.Applies(index));
            }

            _verified = true;
        }

        private void RequireVerified()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_verified
                || _after is null)
            {
                throw Invariant("Actual selected effects and native after applicability have not been verified.");
            }

            _after.RequireCurrent();
        }

        private int Position(
            GraphHostReadDomainBinding binding
        )
        {
            for (var index = 0; index < _bindings.Count; index++)
            {
                if (ReferenceEquals(_bindings[index], binding))
                {
                    return index;
                }
            }

            throw Invariant("The population belongs to another actual selected write binding.");
        }

        private Group[] AddIntrinsic(
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons
        )
        {
            var result = new Group[_bindings.Count];

            for (var index = 0; index < result.Length; index++)
            {
                var start = comparisons.Count;

                if (_intrinsic[index] is { } intrinsic)
                {
                    for (var position = 0; position < intrinsic.Values.Count; position++)
                    {
                        comparisons.Add(
                            new MySqlGraphNativeProtectionRead.Comparison(
                                intrinsic.Column,
                                intrinsic.Expected,
                                intrinsic.Values[position]));
                    }
                }

                result[index] = new Group(start, comparisons.Count - start, _intrinsic[index] is null);
            }

            return result;
        }

        private static Group AddValues(
            IReadOnlyDictionary<IProperty, object?> values,
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons
        )
        {
            var start = comparisons.Count;

            foreach (var (property, value) in values)
            {
                comparisons.Add(new MySqlGraphNativeProtectionRead.Comparison(property, property, value));
            }

            return new Group(start, comparisons.Count - start);
        }

        private Dictionary<IProperty, object?> Address(
            GraphHostProofSaveAttempt? attempt,
            bool original
        )
        {
            var values = new Dictionary<IProperty, object?>(_locator.Count);

            // WHY: Address appends _locator entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _locator.Count; index++)
            {
                var property = _locator[index];
                values.Add(
                    property,
                    attempt is null
                        ? Entry.Value(property, original)
                        : Entry.FinalValue(property, attempt));
            }

            return values;
        }

        private Dictionary<IProperty, object?> Values(
            GraphHostProofSaveAttempt attempt
        )
        {
            var values = new Dictionary<IProperty, object?>();

            // WHY: Values appends Entry.Properties entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < Entry.Properties.Count; index++)
            {
                var property = Entry.Properties[index];

                if (Entry.IsWritten(property))
                {
                    values.Add(property, Entry.FinalValue(property, attempt));
                }
            }

            return values;
        }

        private async ValueTask<NativeRow> ReadAsync(
            IReadOnlyDictionary<IProperty, object?> address,
            IReadOnlyList<IProperty> projection,
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            Group[] types,
            CancellationToken cancellationToken
        )
        {
            var reserved = checked((long)projection.Count + comparisons.Count + types.Length + 1);
            _scope.Execution.Retain(reserved);
            MySqlGraphNativeProtectionRead? read = null;
            Exception? failure = null;
            object?[]? values = null;
            bool[]? matches = null;
            NativeRow? result = null;

            try
            {
                var index = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        _scope,
                        _table,
                        _locator,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!StringComparer.Ordinal.Equals(index, "PRIMARY"))
                {
                    throw Invariant("The complete Host-effect locator requires its qualified native primary key.");
                }

                read = await MySqlGraphNativeProtectionRead
                    .OpenComparedAsync(
                        _scope,
                        _table,
                        projection,
                        address,
                        index,
                        MySqlGraphWriterLock.Share,
                        comparisons,
                        cancellationToken)
                    .ConfigureAwait(false);

                var native = read.RequireNativeReader();

                if (native.FieldCount != projection.Count + comparisons.Count)
                {
                    throw Invariant("The native Host-effect projection has an unexpected mapped shape.");
                }

                if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    _scope.Execution.AcquireTransition();
                    values = new object?[projection.Count];
                    matches = new bool[comparisons.Count];

                    for (var position = 0; position < values.Length; position++)
                    {
                        var property = projection[position];
                        values[position] = MySqlGraphProjection.Snapshot(
                            property,
                            MySqlGraphValueReader.ReadValue(native, position, property.GetRelationalTypeMapping()));
                    }

                    for (var position = 0; position < matches.Length; position++)
                    {
                        matches[position] = native.GetBoolean(projection.Count + position);
                    }

                    if (await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("A complete physical Host effect locator returned multiple rows.");
                    }
                }

                if (await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("The native Host-effect projection returned an additional result set.");
                }

                _scope.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_scope.Boundary, read, failure)
                .ConfigureAwait(false);

            if (failure is null)
            {
                try
                {
                    await (read ?? throw Invariant("The genuine native Host-effect reader is absent."))
                        .CompleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    _scope.Validate(cancellationToken);
                    result = new NativeRow(
                        _scope,
                        _table,
                        read,
                        values,
                        matches,
                        types,
                        reserved);
                }
                catch (Exception completion)
                {
                    failure = completion;
                }
            }

            if (failure is not null)
            {
                try
                {
                    read?.Abandon();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(_scope.Boundary, failure, cleanup);
                }

                failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, reserved, failure);
            }

            GraphReadCleanup.Throw(failure);

            return result ?? throw Invariant("The genuine native Host-effect result was not published.");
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

        /// <summary>
        /// Publishes detached scalars only after genuine native reading, cleanup and table completion.
        /// </summary>
        private sealed class NativeRow
            : IDisposable
        {
            private readonly bool[]? _matches;
            private readonly MySqlGraphNativeProtectionRead _producer;
            private readonly long _reserved;
            private readonly MySqlGraphMutationScope _scope;
            private readonly MySqlGraphMutationTable _table;
            private readonly Group[] _types;
            private readonly object?[]? _values;

            private bool _disposed;

            // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange
            // them as object.
            public NativeRow(
                MySqlGraphMutationScope scope,
                MySqlGraphMutationTable table,
                MySqlGraphNativeProtectionRead producer,
                object?[]? values,
                bool[]? matches,
                Group[] types,
                long reserved
            )
            {
                _scope = scope;
                _table = table;
                _producer = producer;
                _values = values;
                _matches = matches;
                _types = types;
                _reserved = reserved;
            }

            internal bool Exists => _values is not null;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                if (_values is not null)
                {
                    Array.Clear(_values);
                }

                if (_matches is not null)
                {
                    Array.Clear(_matches);
                }

                Array.Clear(_types);
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        _scope.Boundary,
                        _scope.Execution,
                        _reserved,
                        null));
            }

            internal void RequireCurrent()
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _producer.RequireCompletedTable(_scope, _table);
            }

            internal object? Value(
                int index,
                IProperty property
            )
            {
                RequireCurrent();

                return MySqlGraphProjection.Snapshot(
                    property,
                    (_values
                        ?? throw Invariant("An absent native row has no retained scalar values."))[index]);
            }

            internal bool Applies(
                int binding
            )
            {
                RequireCurrent();
                var group = _types[binding];

                if (!Exists)
                {
                    return false;
                }

                if (group.Unconditional)
                {
                    return true;
                }

                for (var index = group.Start; index < group.Start + group.Count; index++)
                {
                    if (_matches![index])
                    {
                        return true;
                    }
                }

                return false;
            }

            internal bool All(
                Group group
            )
            {
                RequireCurrent();

                if (!Exists)
                {
                    return false;
                }

                for (var index = group.Start; index < group.Start + group.Count; index++)
                {
                    if (!_matches![index])
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }
}
