namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Matches private address uses against observed principals and a protected owner read.</summary>
internal static class MySqlGraphPrivateProofMembership
{
    /// <summary>Intersects all native private uses with observed principals and a locking owner read.</summary>
    internal static async ValueTask<bool> ExistsObservedAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPrivateProofDomains domains,
        MySqlGraphPhysicalSource.Page page,
        int ordinal,
        bool reversed,
        LambdaExpression? ownerParticipation,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var frame = protection.Frame;
        frame.Validate(cancellationToken);
        var owner = binding.Owner ?? throw Invalid("An instance private prefix has no row-address membership.");
        var retained = checked(1L + 4L * binding.Origins.Sum(coordinate => coordinate.Uses.Count));
        frame.Execution.Retain(retained);
        var populations = new List<MySqlGraphObservedRelation>();
        MySqlGraphObservedRelation.ObservedQueryInputs? queryInputs = null;
        MySqlGraphWriteProtection.CurrentSource? current = null;
        MySqlGraphWriteProtection.CurrentPage? owners = null;
        Exception? failure = null;
        var populationRecords = 0L;
        var result = false;

        try
        {
            var (relations, ownerUses, occurrences) = SelectAddressUses(
                frame,
                binding,
                domains,
                reversed,
                cancellationToken);

            var inputs = MySqlGraphNativeReadDependency.ObservePrivateRow(
                frame,
                protection.Binding,
                page,
                ordinal,
                relations);

            var row = Expression.Parameter(owner.Metadata.ClrType, "privateProofOwner");
            var predicate = ownerParticipation is null
                ? Expression.Constant(true)
                : MySqlGraphProjection.Apply(ownerParticipation, row);

            if (owner.Kind is GraphSourceKind.Edge
                && !protection.Descriptor.IsMultigraph)
            {
                var kind = MySqlGraphOriginalIdentity.Kind(protection.Descriptor, owner, row);
                var legal = reversed
                    ? Expression.Equal(kind, Expression.Convert(Expression.Constant(EdgeKind.Undirected), kind.Type))
                    : Expression.NotEqual(kind, Expression.Constant(null, kind.Type));

                predicate = Expression.AndAlso(predicate, legal);
            }

            foreach (var (occurrenceKey, occurrence) in occurrences)
            {
                var key = occurrenceKey.Key;
                var population = Resolve(owner, key);
                var principal = population.Layout.Source;
                var original = Expression.Parameter(principal.Metadata.ClrType, "privateProofPrincipal");
                var root = population.Query;
                var carrier = Expression.Parameter(root.ElementType, "privateProofCarrier");
                var match = occurrence.Projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin foreign
                    ? MySqlGraphOriginalIdentity.EqualEndpointObserved(
                        protection.Descriptor,
                        principal,
                        principal.Key!,
                        original,
                        owner,
                        GraphPrivateProofSchema.Opposite(binding, foreign.Key),
                        row,
                        Resolve)
                    : MySqlGraphPrivateProofAddressAgreement.MatchForeignKey(key, row, original);

                var mapped = MySqlGraphSourceQuery.RemapObserved(population.Layout, original, carrier, match);
                var matching = MySqlGraphSourceQuery.Where(root, Expression.Lambda(mapped, carrier));
                var multiplicity = MySqlGraphPrivateProofAddressAgreement.Multiplicity(
                    population.Layout,
                    matching,
                    carrier);

                var constrained = MySqlGraphSourceQuery.NativeObservedInputRoot(
                    population,
                    inputs,
                    occurrence.Uses);

                var present = MySqlGraphSourceQuery.Any(constrained, Expression.Lambda(mapped, carrier));
                predicate = Expression.AndAlso(
                    predicate,
                    Expression.AndAlso(
                        Expression.Equal(multiplicity, Expression.Constant(1L)),
                        present));

                if (occurrence.Projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin sourceForeign)
                {
                    var opposite = GraphPrivateProofSchema.Opposite(binding, sourceForeign.Key);

                    if (opposite.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
                    {
                        var inputPopulation = Resolve(owner, opposite);
                        var inputRoot = inputPopulation.Query;
                        var inputOriginal = Expression.Parameter(
                            inputPopulation.Layout.Source.Metadata.ClrType,
                            "privateCanonicalInput");

                        var inputCarrier = Expression.Parameter(inputRoot.ElementType, "privateCanonicalCarrier");
                        var inputMatch = MySqlGraphPrivateProofAddressAgreement.MatchForeignKey(
                            opposite,
                            row,
                            inputOriginal);

                        var inputMapped = MySqlGraphSourceQuery.RemapObserved(
                            inputPopulation.Layout,
                            inputOriginal,
                            inputCarrier,
                            inputMatch);

                        var inputQuery = MySqlGraphSourceQuery.Where(
                            inputRoot,
                            Expression.Lambda(inputMapped, inputCarrier));

                        var inputMultiplicity = MySqlGraphPrivateProofAddressAgreement.Multiplicity(
                            inputPopulation.Layout,
                            inputQuery,
                            inputCarrier);

                        predicate = Expression.AndAlso(
                            predicate,
                            Expression.Equal(inputMultiplicity, Expression.Constant(1L)));
                    }
                }
            }

            queryInputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromPrivate(
                frame,
                protection.Binding,
                inputs,
                populations);

            await queryInputs
                .ObserveAsync(cancellationToken)
                .ConfigureAwait(false);

            current = scope.OpenObservedFeatureSource(
                owner,
                MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(owner),
                Expression.Lambda(predicate, row),
                queryInputs,
                ownerUses);

            owners = await current
                .ReadAsync(1, cancellationToken)
                .ConfigureAwait(false);

            result = owners is { Count: 1 };

            MySqlGraphObservedRelation Resolve(
                GraphSourceDescriptor dependent,
                GraphKeyDescriptor endpoint
            )
            {
                var population = observed(dependent, endpoint);
                population.RequireCurrent(frame, protection.Descriptor);

                if (!ReferenceEquals(population.Layout.DependentSource, dependent)
                    || !ReferenceEquals(population.Layout.Endpoint, endpoint))
                {
                    throw Invalid("The private inverse selected another observed principal occurrence.");
                }

                if (!populations.Contains(population))
                {
                    frame.Execution.Retain(1);

                    try
                    {
                        populations.Add(population);
                        populationRecords++;
                    }
                    catch (Exception primary)
                    {
                        GraphReadCleanup.Throw(
                            MySqlGraphMutationCleanup.Release(
                                frame.Boundary,
                                frame.Execution,
                                1,
                                primary));

                        throw;
                    }
                }

                return population;
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = Release(owners, failure);
        failure = Release(current, failure);

        if (failure is null
            && queryInputs is not null)
        {
            try
            {
                await queryInputs
                    .ObserveAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        failure = Release(queryInputs, failure);
        populations.Clear();
        GraphReadCleanup.Throw(
            MySqlGraphMutationCleanup.Release(
                frame.Boundary,
                frame.Execution,
                checked(retained + populationRecords),
                failure));

        return result;

        Exception? Release(
            IDisposable? resource,
            Exception? primary
        )
        {
            var cleanup = GraphReadCleanup.Capture(resource, null);

            return cleanup is null
                ? primary
                : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
        }
    }

    /// <summary>Resolves the native input relation for every observed private address use.</summary>
    private static (List<MySqlGraphNativeColumnFacts.Relation> Relations,
        List<(int Input, IProperty Property)> OwnerUses,
        Dictionary<(GraphKeyDescriptor Key, bool CanonicalReverse), Occurrence> Occurrences) SelectAddressUses(
            MySqlGraphMutationScope frame,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphPrivateProofDomains domains,
            bool reversed,
            CancellationToken cancellationToken
        )
    {
        var relations = new List<MySqlGraphNativeColumnFacts.Relation>();
        var ownerUses = new List<(int Input, IProperty Property)>();
        var occurrences = new Dictionary<(GraphKeyDescriptor Key, bool CanonicalReverse), Occurrence>();

        for (var coordinate = 0; coordinate < binding.Origins.Count; coordinate++)
        {
            for (var use = 0; use < binding.Origins[coordinate].Uses.Count; use++)
            {
                frame.Execution.Checkpoint(cancellationToken);
                frame.Execution.AcquireTransition();
                var projection = GraphPrivateProofSchema.Project(binding, coordinate, use, reversed);
                var relation = domains.Inverse(coordinate, use, reversed);

                if (relation is null)
                {
                    continue;
                }

                var input = relations.Count;
                relations.Add(relation);

                if (ReferenceEquals(domains.Source(projection), binding.Owner))
                {
                    ownerUses.Add((input, relation.Destination));
                }
                else
                {
                    var key = projection.Key
                        ?? throw Invalid("A principal private use lost its exact endpoint occurrence.");

                    var occurrenceKey = (key, projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin);

                    if (!occurrences.TryGetValue(occurrenceKey, out var occurrence))
                    {
                        occurrence = new Occurrence(projection);
                        occurrences.Add(occurrenceKey, occurrence);
                    }

                    occurrence.Uses.Add((input, relation.Destination));
                }
            }
        }

        return (relations, ownerUses, occurrences);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) =>
        new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed class Occurrence
    {
        public Occurrence(
            GraphPrivateProofSchema.AddressProjection projection
        )
        {
            Projection = projection;
            Uses = [];
        }

        internal GraphPrivateProofSchema.AddressProjection Projection { get; }
        internal List<(int Input, IProperty Property)> Uses { get; }
    }
}
