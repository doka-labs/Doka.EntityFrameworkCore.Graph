namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds complete typed feature-domain inputs through their captured native comparison rules.</summary>
internal static partial class MySqlGraphFeatureProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    private sealed partial class Builder
    {
        private async ValueTask<Dictionary<IProperty, object?>?> KeyValuesAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor key,
            GraphSourceKey value,
            GraphInstanceKey? graph,
            CancellationToken cancellationToken
        )
        {
            var parts = Snapshot(key, value);

            if (!await MySqlGraphNativeLiteralEquality
                .MatchAsync(Frame, key, parts, cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            var values = new Dictionary<IProperty, object?>();

            // WHY: Known graph scopes use the installed child scope/owner prefix. Unknown
            // domain resolution instead uses the installed owner-first access path.
            await AddScopeAsync(source, graph, values, cancellationToken)
                .ConfigureAwait(false);

            await AddMappedAsync(key, parts, values, cancellationToken)
                .ConfigureAwait(false);

            return values;
        }

        private async ValueTask<Dictionary<IProperty, object?>?> AlternativeAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor key,
            GraphSourceKey value,
            GraphInstanceKey? graph,
            CancellationToken cancellationToken
        )
        {
            if (!key.CanonicalType.IsGenericType
                || key.CanonicalType.GetGenericTypeDefinition() != typeof(SimpleEdgeKey<>))
            {
                return null;
            }

            var simple = GraphRelationalCanonicalIdentity.ReadSimpleKey(value);

            if (simple.Kind is not EdgeKind.Undirected)
            {
                return null;
            }

            var reverse = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                key.CanonicalType,
                simple.Second,
                simple.First,
                simple.Kind);

            return await KeyValuesAsync(source, key, reverse, graph, cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask<Dictionary<IProperty, object?>> ScopeAsync(
            GraphSourceDescriptor source,
            GraphInstanceKey graph,
            CancellationToken cancellationToken
        )
        {
            var values = new Dictionary<IProperty, object?>();
            await AddScopeAsync(source, graph, values, cancellationToken)
                .ConfigureAwait(false);

            return values;
        }

        private async Task AddScopeAsync(
            GraphSourceDescriptor source,
            GraphInstanceKey? graph,
            Dictionary<IProperty, object?> values,
            CancellationToken cancellationToken
        )
        {
            if (source.GraphKey is not { } scope
                || graph is null)
            {
                return;
            }

            if (FindScope(source) is { } captured)
            {
                var table = new MySqlGraphMutationTable(
                    source.Metadata,
                    Binding.Context.GetService<ISqlGenerationHelper>());

                foreach (var (property, value) in captured.BindValues(Frame, table))
                {
                    await AddAsync(values, property, value, cancellationToken)
                        .ConfigureAwait(false);
                }

                return;
            }

            var parts = Snapshot(scope, graph);

            if (!await MySqlGraphNativeLiteralEquality
                .MatchAsync(Frame, scope, parts, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The native scope differs from this source's complete literal family.");
            }

            for (var index = 0; index < scope.Components.Count; index++)
            {
                if (scope.Components[index].Property is { } property)
                {
                    await AddAsync(values, property.Metadata, parts[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        private async Task AddAsync(
            Dictionary<IProperty, object?> values,
            IProperty property,
            object? value,
            CancellationToken cancellationToken
        )
        {
            if (values.TryGetValue(property, out var previous))
            {
                var collation = Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                        fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name)
                    ?.Collation;

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        property.GetRelationalTypeMapping(),
                        collation,
                        previous,
                        value,
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("One physical scope/owner property received incompatible native coordinates.");
                }

                return;
            }

            values.Add(property, MySqlGraphNativeParameter.SnapshotMappedValue(property, value));
        }

        private async Task AddMappedAsync(
            GraphKeyDescriptor key,
            object?[] parts,
            Dictionary<IProperty, object?> values,
            CancellationToken cancellationToken
        )
        {
            for (var index = 0; index < key.Components.Count; index++)
            {
                if (key.Components[index].Property is { } property)
                {
                    await AddAsync(values, property.Metadata, parts[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        private async Task AddDomainAsync(
            GraphKeyDescriptor key,
            object?[] parts,
            CancellationToken cancellationToken
        )
        {
            // WHY: Native collations can equate different CLR values. The bounded retained
            // domain set must use that same native equality and ordering instead of CLR hashing.
            var ordering = _domainKey ??= key;
            var ordered = new object?[ordering.Components.Count];

            for (var index = 0; index < ordered.Length; index++)
            {
                var component = GraphRelationalCanonicalIdentity.Component(key, ordering.Components[index].Path);
                ordered[index] = parts[component.Index];
            }

            var low = 0;
            var high = _domains.Count;

            while (low < high)
            {
                var middle = low + (high - low) / 2;
                var comparison = await MySqlGraphNativeLiteralEquality
                    .CompareKeysAsync(
                        Frame,
                        ordering,
                        ordered,
                        _domains[middle].Parts,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (comparison == 0)
                {
                    return;
                }

                if (comparison < 0)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            Frame.Execution.Retain(1);

            try
            {
                _domains.Insert(low, new Domain(MySqlGraphProjection.Compose(ordering, ordered), ordered));
            }
            catch
            {
                Frame.Execution.Release(1);

                throw;
            }
        }

        private Task AddFixedDomainAsync(
            object value,
            CancellationToken operationCancellationToken
        )
        {
            Frame.Execution.Checkpoint(operationCancellationToken);

            if (_domains.Count == 0)
            {
                Frame.Execution.Retain(1);

                try
                {
                    _domains.Add(new Domain(value, []));
                }
                catch
                {
                    Frame.Execution.Release(1);

                    throw;
                }
            }

            return Task.CompletedTask;
        }

        private GraphSourceDescriptor Declared(
            string path
        ) => Binding.Descriptor.Sources.Single(source =>
            StringComparer.Ordinal.Equals(source.Path, path));

        private static IProperty[] Required(
            GraphSourceDescriptor source
        ) => MySqlGraphWriteProtection
            .MaintenanceScope
            .RequiredProperties(source)
            .Concat(
                source.Kind is GraphSourceKind.Recurrence
                    ? source
                        .Roles
                        .Single(role => role.Kind is GraphRoleKind.RecurrenceRuleKey)
                        .Properties
                        .Select(property => property.Metadata)
                    : [])
            .Concat(
                GraphSourceScope.IsAuxiliary(source.Kind)
                    ? GraphSourceScope
                        .OwnerRole(source)
                        .Properties
                        .Select(property => property.Metadata)
                    : [])
            .Distinct()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        private static IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> Comparisons(
            GraphSourceDescriptor source
        ) => source.EdgeKind is { } kind
            ?
            [
                new MySqlGraphNativeProtectionRead.Comparison(
                    kind.Metadata,
                    kind.Metadata,
                    MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Directed)
                        .Value),
                new MySqlGraphNativeProtectionRead.Comparison(
                    kind.Metadata,
                    kind.Metadata,
                    MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Undirected)
                        .Value),
            ]
            : [];
    }
}
