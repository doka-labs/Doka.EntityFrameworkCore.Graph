namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Resolves actual native feature-owner and endpoint domains independently of physical closure acquisition.
/// </summary>
internal static partial class MySqlGraphFeatureProtection
{
    private sealed partial class Builder
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>
        /// Resolves frozen source endpoints against actual native principals before a simple owner exists.
        /// </summary>
        internal async ValueTask<GraphSourceKey> PotentialSimpleOwnerAsync(
            GraphSourceDescriptor source,
            Type keyType,
            Func<IProperty, object?> value,
            GraphInstanceKey graph,
            CancellationToken cancellationToken
        )
        {
            var from = await EndpointInputAsync(source.SourceKey!, value, graph, cancellationToken)
                .ConfigureAwait(false);

            var to = await EndpointInputAsync(source.TargetKey!, value, graph, cancellationToken)
                .ConfigureAwait(false);

            var kind = Binding.Descriptor.Kind is GraphKind.Undirected
                ? EdgeKind.Undirected
                : EdgeKind.Directed;

            if (source.EdgeKind is { } column)
            {
                var property = column.Metadata;
                var mapping = property.GetRelationalTypeMapping();
                var collation = Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                        fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name)
                    ?.Collation;

                var selected = value(property);
                var directed = await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        mapping,
                        collation,
                        selected,
                        MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Directed)
                            .Value,
                        cancellationToken)
                    .ConfigureAwait(false);

                var undirected = await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        mapping,
                        collation,
                        selected,
                        MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Undirected)
                            .Value,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (directed == undirected)
                {
                    throw Invariant("The potential simple owner has no unambiguous actual mapped edge kind.");
                }

                kind = directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected;
            }

            return GraphRelationalCanonicalIdentity.CreateSimpleKey(keyType, from, to, kind);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private async ValueTask<GraphSourceKey> EndpointInputAsync(
            GraphKeyDescriptor endpoint,
            Func<IProperty, object?> value,
            GraphInstanceKey graph,
            CancellationToken cancellationToken
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                var parts = endpoint
                    .Components
                    .Select(component => component.Property is { } property
                        ? value(property.Metadata)
                        : component.Literal!.Value)
                    .ToArray();

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchAsync(Frame, endpoint, parts, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("The frozen endpoint differs from its declared complete native literal family.");
                }

                return GraphSourceKey.FromTracked(
                    endpoint.CanonicalType,
                    MySqlGraphProjection.Compose(endpoint, parts));
            }

            var principal = Declared(endpoint.PrincipalSourcePath!);
            var address = new Dictionary<IProperty, object?>();

            for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
            {
                address.Add(endpoint.PrincipalKey[index].Metadata, value(endpoint.DependentForeignKey[index].Metadata));
            }

            await AddScopeAsync(principal, graph, address, cancellationToken)
                .ConfigureAwait(false);

            var range = await MySqlGraphPhysicalSource
                .AcquireAsync(Frame, principal.Metadata, address, cancellationToken)
                .ConfigureAwait(false);

            AddRoot(range);
            using var cursor = range.OpenCursor(Required(principal));
            using var page = await cursor
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count != 1)
            {
                throw new GraphReferenceException(
                    GraphReferenceRole.Node,
                    "A potential simple owner requires one actual canonical endpoint principal.");
            }

            return GraphSourceKey.FromTracked(
                principal.Key!.CanonicalType,
                MySqlGraphProjection.Compose(principal.Key!, ReadParts(principal.Key!, page, 0)));
        }

        internal async ValueTask ResolveAsync(
            GraphSourceDescriptor child,
            GraphSourceKey value,
            CancellationToken cancellationToken
        )
        {
            var parent = Declared(child.OwnerPath ?? throw Invariant("The source has no actual declared owner."));
            await LookupAsync(
                    parent,
                    value,
                    null,
                    async (page, row, operationCancellationToken) =>
                    {
                        if (parent.GraphKey is { } scope)
                        {
                            await AddDomainAsync(scope, ReadParts(scope, page, row), operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                        else if (Binding.Descriptor.FixedInstanceKey is { } fixedGraph)
                        {
                            await AddFixedDomainAsync(
                                    fixedGraph.UntypedValue,
                                    operationCancellationToken: operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            var parentRole = GraphSourceScope.OwnerRole(parent);
                            var next = GraphSourceKey.FromTracked(
                                parentRole.KeyBinding!.CanonicalType,
                                MySqlGraphProjection.Compose(
                                    parentRole.KeyBinding!,
                                    ReadParts(
                                        parentRole.KeyBinding!,
                                        page,
                                        row)));

                            await ResolveAsync(parent, next, operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask LookupAsync(
            GraphSourceDescriptor parent,
            GraphSourceKey value,
            GraphInstanceKey? graph,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken,
            bool retainRanges = false
        )
        {
            if (parent.Kind is GraphSourceKind.Edge
                && !Binding.Descriptor.IsMultigraph)
            {
                var simple = GraphRelationalCanonicalIdentity.ReadSimpleKey(value);
                await SimpleLookupAsync(
                        parent,
                        simple.First,
                        simple.Second,
                        simple.Kind,
                        graph,
                        consume,
                        cancellationToken,
                        retainRanges)
                    .ConfigureAwait(false);

                if (simple.Kind is EdgeKind.Undirected
                    && await MySqlGraphNativeLiteralEquality
                        .CompareKeysAsync(
                            Frame,
                            parent.SourceKey!,
                            MySqlGraphProjection.Split(parent.SourceKey!, simple.First),
                            MySqlGraphProjection.Split(parent.SourceKey!, simple.Second),
                            cancellationToken)
                        .ConfigureAwait(false)
                    != 0)
                {
                    await SimpleLookupAsync(
                            parent,
                            simple.Second,
                            simple.First,
                            simple.Kind,
                            graph,
                            consume,
                            cancellationToken,
                            retainRanges)
                        .ConfigureAwait(false);
                }

                return;
            }

            var key = GraphRelationalCanonicalIdentity.ParentKey(parent)
                ?? throw Invariant("A physical parent lost its canonical key.");

            await DirectLookupAsync(
                    parent,
                    key,
                    value,
                    graph,
                    consume,
                    cancellationToken,
                    retainRanges)
                .ConfigureAwait(false);
        }

        private async ValueTask DirectLookupAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor key,
            GraphSourceKey value,
            GraphInstanceKey? graph,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken,
            bool retainRanges = false
        )
        {
            var values = await KeyValuesAsync(source, key, value, graph, cancellationToken)
                .ConfigureAwait(false);

            if (values is null)
            {
                return;
            }

            await ReadLookupRangeAsync(source, values, consume, retainRanges, cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask SimpleLookupAsync(
            GraphSourceDescriptor source,
            GraphSourceKey from,
            GraphSourceKey to,
            EdgeKind kind,
            GraphInstanceKey? graph,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken,
            bool retainRanges = false
        )
        {
            await EndpointAsync(
                    source.SourceKey!,
                    from,
                    graph,
                    async (first, firstGraph, operationCancellationToken) =>
                    {
                        await EndpointAsync(
                                source.TargetKey!,
                                to,
                                firstGraph,

                                // WHY: Mapped column values and key components carry the CLR types of their EF Core
                                // properties; EF Core and ADO.NET exchange them as object.
                                async (second, secondGraph, callbackCancellationToken) =>
                                {
                                    var values = new Dictionary<IProperty, object?>(first);

                                    foreach (var pair in second)
                                    {
                                        await AddAsync(values, pair.Key, pair.Value, callbackCancellationToken)
                                            .ConfigureAwait(false);
                                    }

                                    if (source.EdgeKind is { } property)
                                    {
                                        await AddAsync(
                                                values,
                                                property.Metadata,
                                                MySqlGraphOriginalIdentity.KindConstant(source, kind)
                                                    .Value,
                                                callbackCancellationToken)
                                            .ConfigureAwait(false);
                                    }
                                    else if (Binding.Descriptor.Kind is GraphKind.Undirected
                                        != kind is EdgeKind.Undirected)
                                    {
                                        return;
                                    }

                                    await AddScopeAsync(source, secondGraph, values, callbackCancellationToken)
                                        .ConfigureAwait(false);

                                    await ReadLookupRangeAsync(
                                            source,
                                            values,
                                            consume,
                                            retainRanges,
                                            callbackCancellationToken)
                                        .ConfigureAwait(false);
                                },
                                operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Transfers only an actually acquired native range when its caller needs a reusable prefix.</summary>
        private async ValueTask ReadLookupRangeAsync(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> values,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            bool retainRanges,
            CancellationToken cancellationToken
        )
        {
            var range = await MySqlGraphPhysicalSource
                .AcquireAsync(Frame, source.Metadata, values, cancellationToken)
                .ConfigureAwait(false);

            if (retainRanges)
            {
                AddRoot(range);
            }

            try
            {
                using var cursor = range.OpenCursor(Required(source), Comparisons(source));

                while (true)
                {
                    using var page = await cursor
                        .ReadAsync(PageSize, cancellationToken)
                        .ConfigureAwait(false);

                    if (page is null)
                    {
                        return;
                    }

                    for (var ordinal = 0; ordinal < page.Count; ordinal++)
                    {
                        await consume(page, ordinal, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                if (!retainRanges)
                {
                    range.Dispose();
                }
            }
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        private async ValueTask EndpointAsync(
            GraphKeyDescriptor endpoint,
            GraphSourceKey value,
            GraphInstanceKey? graph,
            Func<Dictionary<IProperty, object?>, GraphInstanceKey?, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                var parts = Snapshot(endpoint, value);

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchAsync(Frame, endpoint, parts, cancellationToken)
                    .ConfigureAwait(false))
                {
                    return;
                }

                var values = new Dictionary<IProperty, object?>();
                await AddMappedAsync(endpoint, parts, values, cancellationToken)
                    .ConfigureAwait(false);

                await consume(values, graph, cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            var principal = Declared(endpoint.PrincipalSourcePath!);
            await DirectLookupAsync(
                    principal,
                    principal.Key!,
                    value,
                    graph,
                    async (page, row, operationCancellationToken) =>
                    {
                        var values = new Dictionary<IProperty, object?>();

                        for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
                        {
                            values.Add(
                                endpoint.DependentForeignKey[index].Metadata,
                                page.Value(row, endpoint.PrincipalKey[index].Metadata));
                        }

                        var actualGraph = graph
                            ?? (principal.GraphKey is { } scope
                                ? GraphInstanceKey.FromTracked(
                                    Binding.Descriptor.GraphKeyType,
                                    MySqlGraphProjection.Compose(scope, ReadParts(scope, page, row)))
                                : Binding.Descriptor.FixedInstanceKey);

                        await consume(values, actualGraph, operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask<GraphSourceKey?> OwnerAsync(
            GraphSourceDescriptor parent,
            MySqlGraphPhysicalSource.Page page,
            int row,
            GraphKeyDescriptor childKey,
            CancellationToken cancellationToken
        )
        {
            if (parent.Kind is not GraphSourceKind.Edge
                || Binding.Descriptor.IsMultigraph)
            {
                var key = GraphRelationalCanonicalIdentity.ParentKey(parent)
                    ?? throw Invariant("A physical parent lost its complete canonical key.");

                return GraphSourceKey.FromTracked(
                    key.CanonicalType,
                    MySqlGraphProjection.Compose(key, ReadParts(key, page, row)));
            }

            var kind = true switch
            {
                _ when parent.EdgeKind is null => true switch
                {
                    _ when Binding.Descriptor.Kind is GraphKind.Undirected => EdgeKind.Undirected,
                    _ => EdgeKind.Directed,
                },
                _ when page.Comparison(row, 0) == page.Comparison(row, 1) => null,
                _ => (EdgeKind?)(true switch
                {
                    _ when page.Comparison(row, 0) => EdgeKind.Directed,
                    _ => EdgeKind.Undirected,
                }),
            };

            if (kind is null)
            {
                return null;
            }

            var from = await ReadEndpointAsync(parent.SourceKey!, page, row, cancellationToken)
                .ConfigureAwait(false);

            var to = await ReadEndpointAsync(parent.TargetKey!, page, row, cancellationToken)
                .ConfigureAwait(false);

            return from is null || to is null
                ? null
                : GraphRelationalCanonicalIdentity.CreateSimpleKey(childKey.CanonicalType, from, to, kind.Value);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private async ValueTask<GraphSourceKey?> ReadEndpointAsync(
            GraphKeyDescriptor endpoint,
            MySqlGraphPhysicalSource.Page page,
            int row,
            CancellationToken cancellationToken
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                return GraphSourceKey.FromTracked(
                    endpoint.CanonicalType,
                    MySqlGraphProjection.Compose(endpoint, ReadParts(endpoint, page, row)));
            }

            var principal = Declared(endpoint.PrincipalSourcePath!);
            var values = new Dictionary<IProperty, object?>();

            for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
            {
                values.Add(
                    endpoint.PrincipalKey[index].Metadata,
                    page.Value(row, endpoint.DependentForeignKey[index].Metadata));
            }

            using var range = await MySqlGraphPhysicalSource
                .AcquireAsync(
                    Frame,
                    principal.Metadata,
                    values,
                    cancellationToken)
                .ConfigureAwait(false);

            using var cursor = range.OpenCursor(Required(principal));
            using var found = await cursor
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (found is null)
            {
                return null;
            }

            if (found.Count != 1)
            {
                throw Invariant("A declared physical principal key returned several actual principals.");
            }

            return GraphSourceKey.FromTracked(
                principal.Key!.CanonicalType,
                MySqlGraphProjection.Compose(principal.Key!, ReadParts(principal.Key!, found, 0)));
        }
    }
}
