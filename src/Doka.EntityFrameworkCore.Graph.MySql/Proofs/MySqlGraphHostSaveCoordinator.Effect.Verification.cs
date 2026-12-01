namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    private sealed partial class Effect
    {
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
                && _locator.All(property => !Entry.IsUnknown(property));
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

        internal async Task ObserveBeforeAsync(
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

        internal async Task VerifyAfterAsync(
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
    }
}
