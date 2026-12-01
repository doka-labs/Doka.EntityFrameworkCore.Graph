namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Matches private address uses against observed principals and a protected owner read.</summary>
internal static class MySqlGraphPrivateProofMembership
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        List<MySqlGraphObservedRelation> populations = [];
        MySqlGraphObservedRelation.ObservedQueryInputs? queryInputs = null;
        MySqlGraphWriteProtection.CurrentSource? current = null;
        MySqlGraphWriteProtection.CurrentPage? owners = null;
        Exception? failure = null;
        PredicateBuilder? predicates = null;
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

            predicates = new PredicateBuilder(frame, protection, binding, owner, observed, populations);
            var predicate = predicates.Build(ownerParticipation, reversed, occurrences, inputs);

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
                Expression.Lambda(predicate, predicates.Row),
                queryInputs,
                ownerUses);

            owners = await current
                .ReadAsync(1, cancellationToken)
                .ConfigureAwait(false);

            result = owners is { Count: 1 };
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = Release(frame, owners, failure);
        failure = Release(frame, current, failure);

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

        failure = Release(frame, queryInputs, failure);
        populations.Clear();
        GraphReadCleanup.Throw(
            MySqlGraphMutationCleanup.Release(
                frame.Boundary,
                frame.Execution,
                checked(retained + (predicates?.PopulationRecords ?? 0L)),
                failure));

        return result;
    }

    private static Exception? Release(
        MySqlGraphMutationScope frame,
        IDisposable? resource,
        Exception? primary
    )
    {
        var cleanup = GraphReadCleanup.Capture(resource, null);

        return cleanup is null
            ? primary
            : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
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
        List<MySqlGraphNativeColumnFacts.Relation> relations = [];
        List<(int Input, IProperty Property)> ownerUses = [];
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
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Builds the owner predicate for one private row and records the observed populations it uses.</summary>
    private sealed class PredicateBuilder
    {
        private readonly GraphPrivateProofSchema.Binding _binding;
        private readonly MySqlGraphMutationScope _frame;
        private readonly Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> _observed;
        private readonly GraphSourceDescriptor _owner;
        private readonly List<MySqlGraphObservedRelation> _populations;
        private readonly MySqlGraphWriteProtection _protection;

        internal PredicateBuilder(
            MySqlGraphMutationScope frame,
            MySqlGraphWriteProtection protection,
            GraphPrivateProofSchema.Binding binding,
            GraphSourceDescriptor owner,
            Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed,
            List<MySqlGraphObservedRelation> populations
        )
        {
            _frame = frame;
            _protection = protection;
            _binding = binding;
            _owner = owner;
            _observed = observed;
            _populations = populations;
            Row = Expression.Parameter(owner.Metadata.ClrType, "privateProofOwner");
        }

        internal ParameterExpression Row { get; }

        internal long PopulationRecords { get; private set; }

        internal Expression Build(
            LambdaExpression? ownerParticipation,
            bool reversed,
            Dictionary<(GraphKeyDescriptor Key, bool CanonicalReverse), Occurrence> occurrences,
            MySqlGraphNativeReadDependency.RowInputs inputs
        )
        {
            var predicate = ownerParticipation is null
                ? Expression.Constant(true)
                : MySqlGraphProjection.Apply(ownerParticipation, Row);

            if (_owner.Kind is GraphSourceKind.Edge
                && !_protection.Descriptor.IsMultigraph)
            {
                var kind = MySqlGraphOriginalIdentity.Kind(_protection.Descriptor, _owner, Row);
                var legal = reversed
                    ? Expression.Equal(kind, Expression.Convert(Expression.Constant(EdgeKind.Undirected), kind.Type))
                    : Expression.NotEqual(kind, Expression.Constant(null, kind.Type));

                predicate = Expression.AndAlso(predicate, legal);
            }

            foreach (var (occurrenceKey, occurrence) in occurrences)
            {
                var key = occurrenceKey.Key;
                var population = Resolve(_owner, key);
                var principal = population.Layout.Source;
                var original = Expression.Parameter(principal.Metadata.ClrType, "privateProofPrincipal");
                var root = population.Query;
                var carrier = Expression.Parameter(root.ElementType, "privateProofCarrier");
                var match = occurrence.Projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin foreign
                    ? MySqlGraphOriginalIdentity.EqualEndpointObserved(
                        _protection.Descriptor,
                        principal,
                        principal.Key!,
                        original,
                        _owner,
                        GraphPrivateProofSchema.Opposite(_binding, foreign.Key),
                        Row,
                        Resolve)
                    : MySqlGraphPrivateProofAddressAgreement.MatchForeignKey(key, Row, original);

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
                    var opposite = GraphPrivateProofSchema.Opposite(_binding, sourceForeign.Key);

                    if (opposite.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
                    {
                        predicate = Expression.AndAlso(predicate, SingleCanonicalInput(opposite));
                    }
                }
            }

            return predicate;
        }

        /// <summary>Requires exactly one observed canonical input principal for a joined opposite endpoint.</summary>
        private BinaryExpression SingleCanonicalInput(
            GraphKeyDescriptor opposite
        )
        {
            var inputPopulation = Resolve(_owner, opposite);
            var inputRoot = inputPopulation.Query;
            var inputOriginal = Expression.Parameter(
                inputPopulation.Layout.Source.Metadata.ClrType,
                "privateCanonicalInput");

            var inputCarrier = Expression.Parameter(inputRoot.ElementType, "privateCanonicalCarrier");
            var inputMatch = MySqlGraphPrivateProofAddressAgreement.MatchForeignKey(
                opposite,
                Row,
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

            return Expression.Equal(inputMultiplicity, Expression.Constant(1L));
        }

        private MySqlGraphObservedRelation Resolve(
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint
        )
        {
            var population = _observed(dependent, endpoint);
            population.RequireCurrent(_frame, _protection.Descriptor);

            if (!ReferenceEquals(population.Layout.DependentSource, dependent)
                || !ReferenceEquals(population.Layout.Endpoint, endpoint))
            {
                throw Invalid("The private inverse selected another _observed principal occurrence.");
            }

            if (!_populations.Contains(population))
            {
                _frame.Execution.Retain(1);

                try
                {
                    _populations.Add(population);
                    PopulationRecords++;
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            _frame.Boundary,
                            _frame.Execution,
                            1,
                            primary));

                    throw;
                }
            }

            return population;
        }
    }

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
