namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphConfiguredProofValidation
{
    private sealed partial class Pass<TGraphKey, TNodeKey, TEdgeKey>
    {
        private async Task InspectSourceToProofAsync(
            GraphSourceDescriptor source,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphWriteProtection.PrivateProofSource stored,
            MySqlGraphPrivateProofDomains domains,
            CancellationToken cancellationToken
        )
        {
            var projection = MySqlGraphPrivateProofAddressAgreement.CreateObserved(
                _scope.Protection.Descriptor,
                source,
                binding,
                _scope.Protection.GraphKey,
                Principal);

            using var current = _features.Open(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                await page
                    .EnsureNativeRelationAsync(cancellationToken)
                    .ConfigureAwait(false);

                using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                    _scope.Protection.Frame,
                    _scope.Protection.Binding,
                    page.NativeRelation,
                    EdgePrincipals(source));

                using var values = await _features
                    .ProjectObservedScalarsAsync(
                        page,
                        projection.Row,
                        projection.Reads,
                        inputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                for (var ordinal = 0; ordinal < page.Count; ordinal++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();
                    if (!TryAgreement(projection, values[ordinal], out var kind, out var forward, out var reverse))
                    {
                        Add(
                            page,
                            ordinal,
                            kind,
                            "A current private proof address has no unique complete native principal or kind.");

                        continue;
                    }

                    // WHY: Native owner operands preserve converter and collation semantics; model values
                    // cannot be decoded and re-encoded to manufacture an equivalent private address.
                    using var point = await MySqlGraphPrivateProofOwnerRead
                        .OpenObservedAsync(
                            _scope,
                            _features,
                            stored,
                            domains,
                            page,
                            ordinal,
                            forward,
                            reverse,
                            Principal,
                            cancellationToken)
                        .ConfigureAwait(false);

                    using var answers = await stored
                        .ReadGroupsAsync([point.Group], cancellationToken)
                        .ConfigureAwait(false);

                    var count = answers?.Count ?? 0;

                    if (count != 1)
                    {
                        Add(
                            page,
                            ordinal,
                            kind,
                            count == 0
                                ? "A current source owner has no initialized configured private proof row."
                                : "A current source owner has multiple configured private proof rows.");
                    }
                }
            }
        }

        private async Task InspectProofToSourceAsync(
            GraphSourceDescriptor source,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphWriteProtection.PrivateProofSource stored,
            MySqlGraphPrivateProofDomains domains,
            CancellationToken cancellationToken
        )
        {
            using var cursor = stored.OpenCursor();

            while (true)
            {
                using var page = await cursor
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                for (var ordinal = 0; ordinal < page.Count; ordinal++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();
                    var present = false;
                    using var owners = _features.Open(source);

                    while (!present
                        && await owners
                            .MoveNextRootAsync(cancellationToken)
                            .ConfigureAwait(false))
                    {
                        var participation = Participation(source, owners.CurrentQuery());
                        present = await MySqlGraphPrivateProofMembership
                            .ExistsObservedAsync(
                                _scope,
                                binding,
                                domains,
                                page,
                                ordinal,
                                false,
                                participation,
                                Principal,
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (!present
                            && source.Kind is GraphSourceKind.Edge
                            && !_scope.Protection.Descriptor.IsMultigraph)
                        {
                            present = await MySqlGraphPrivateProofMembership
                                .ExistsObservedAsync(
                                    _scope,
                                    binding,
                                    domains,
                                    page,
                                    ordinal,
                                    true,
                                    participation,
                                    Principal,
                                    cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }

                    if (!present)
                    {
                        _collector.Add(
                            GraphValidationCode.VersionProof,
                            "A configured private proof row has no current participating source owner.");
                    }
                }

                InspectPrivateComponents(page, binding, cancellationToken);
            }
        }

        private static LambdaExpression Participation(
            GraphSourceDescriptor source,
            IQueryable participating
        )
        {
            var candidate = Expression.Parameter(source.Metadata.ClrType, "privateProofOwner");
            var owner = Expression.Parameter(source.Metadata.ClrType, "participatingProofOwner");
            Expression match = Expression.Constant(true);

            // WHY: The feature cursor also carries inherited and atomic owner participation. Its exact
            // physical locator narrows the inverse read without exporting a naked auxiliary table root.
            var locatorProperties = MySqlGraphSourceQuery.Locator(source);

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var propertyIndex = 0; propertyIndex < locatorProperties.Count; propertyIndex++)
            {
                var property = locatorProperties[propertyIndex];

                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(candidate, property),
                        MySqlGraphProjection.Property(owner, property)));
            }

            return Expression.Lambda(
                MySqlGraphSourceQuery.Any(participating, Expression.Lambda(match, owner)),
                candidate);
        }
    }
}
