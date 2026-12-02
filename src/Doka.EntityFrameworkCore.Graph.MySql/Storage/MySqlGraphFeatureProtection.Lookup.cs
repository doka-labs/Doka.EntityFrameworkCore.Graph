namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Resolves actual native feature-owner and endpoint domains independently of physical closure acquisition.
/// </summary>
internal static partial class MySqlGraphFeatureProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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

        internal async Task ResolveAsync(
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

        private async Task LookupAsync(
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

        private async Task DirectLookupAsync(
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
    }
}
