namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class Effect
    {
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

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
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
                    values = EffectValues(native, projection);
                    matches = EffectMatches(native, projection.Count, comparisons.Count);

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
                failure = AbandonRead(read, reserved, failure);
            }

            GraphReadCleanup.Throw(failure);

            return result ?? throw Invariant("The genuine native Host-effect result was not published.");
        }

        // WHY: Effect cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
        // object.
        private static object?[] EffectValues(
            MySqlDataReader native,
            IReadOnlyList<IProperty> projection
        )
        {
            var values = new object?[projection.Count];

            for (var position = 0; position < values.Length; position++)
            {
                var property = projection[position];
                values[position] = MySqlGraphProjection.Snapshot(
                    property,
                    MySqlGraphValueReader.ReadValue(native, position, property.GetRelationalTypeMapping()));
            }

            return values;
        }

        private static bool[] EffectMatches(
            MySqlDataReader native,
            int offset,
            int count
        )
        {
            var matches = new bool[count];

            for (var position = 0; position < matches.Length; position++)
            {
                matches[position] = native.GetBoolean(offset + position);
            }

            return matches;
        }

        private Exception? AbandonRead(
            MySqlGraphNativeProtectionRead? read,
            long reserved,
            Exception failure
        )
        {
            try
            {
                read?.Abandon();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(_scope.Boundary, failure, cleanup);
            }

            return MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, reserved, failure);
        }
    }
}
