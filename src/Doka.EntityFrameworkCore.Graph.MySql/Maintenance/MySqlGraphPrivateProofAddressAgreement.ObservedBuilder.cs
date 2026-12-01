namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPrivateProofAddressAgreement
{
    /// <summary>Builds one observed agreement projection over a single owner row and its claimed principals.</summary>
    private readonly struct ObservedBuilder
    {
        private readonly GraphPrivateProofSchema.Binding _actual;
        private readonly List<PrincipalClaim> _claims = [];
        private readonly GraphModelDescriptor _definition;
        private readonly GraphInstanceKey _graphOperand;
        private readonly Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> _observed;
        private readonly GraphSourceDescriptor _owner;
        private readonly List<Expression> _reads = [];
        private readonly ParameterExpression _row;

        internal ObservedBuilder(
            GraphModelDescriptor definition,
            GraphSourceDescriptor owner,
            GraphPrivateProofSchema.Binding actual,
            GraphInstanceKey graphOperand,
            Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
        )
        {
            _definition = definition;
            _owner = owner;
            _actual = actual;
            _graphOperand = graphOperand;
            _observed = observed;
            _row = Expression.Parameter(owner.Metadata.ClrType, "privateAddressOwner");
        }

        internal Projection Build()
        {
            var forward = Branch(false);
            var forwardIndex = _reads.Count;
            _reads.Add(forward);
            int? reverseIndex = null;
            int? kindIndex = null;

            if (_owner.Kind is GraphSourceKind.Edge
                && !_definition.IsMultigraph)
            {
                var reversed = Branch(true);
                reverseIndex = _reads.Count;
                _reads.Add(reversed);
            }

            if (_owner.Kind is GraphSourceKind.Edge)
            {
                kindIndex = _reads.Count;
                _reads.Add(MySqlGraphOriginalIdentity.Kind(_definition, _owner, _row));
            }

            return new Projection(
                _row,

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                Array.AsReadOnly(_reads.ToArray()),
                forwardIndex,
                reverseIndex,
                kindIndex,

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                Array.AsReadOnly(_claims.ToArray()));
        }

        private Expression Branch(
            bool reversed
        )
        {
            Expression valid = Expression.Constant(true);

            for (var coordinate = 0; coordinate < _actual.Origins.Count; coordinate++)
            {
                Scalar? first = null;
                var uses = _actual.Origins[coordinate].Uses;

                for (var use = 0; use < uses.Count; use++)
                {
                    var projection = GraphPrivateProofSchema.Project(_actual, coordinate, use, reversed);
                    var scalar = Read(projection, coordinate, use);
                    valid = Expression.AndAlso(valid, scalar.Valid);

                    if (first is not null)
                    {
                        var equal = first.Virtual && scalar.Virtual
                            ? MySqlGraphProjection.EqualLiterals(first.Value, scalar.Value)
                            : MySqlGraphProjection.Equal(first.Value, scalar.Value);

                        valid = Expression.AndAlso(valid, equal);
                    }

                    first ??= scalar;
                }

                if (first is null)
                {
                    throw Invalid("A declared private coordinate has no original semantic use.");
                }
            }

            return valid;
        }

        private Scalar Read(
            GraphPrivateProofSchema.AddressProjection projection,
            int coordinate,
            int use
        )
        {
            switch (projection.Origin)
            {
                case GraphPrivateProofSchema.GraphOrigin graph:
                    return GraphScalar(graph, projection);

                case GraphPrivateProofSchema.LiteralOrigin literal:
                    return Direct(Expression.Constant(literal.Literal.Value, literal.Literal.ValueType), true);
                case GraphPrivateProofSchema.OwnerPropertyOrigin property:
                    return Direct(MySqlGraphProjection.Property(_row, property.Property), false);
                case GraphPrivateProofSchema.EdgeKindOrigin kind:
                    return Direct(MySqlGraphProjection.Property(_row, kind.Property), false);
                case GraphPrivateProofSchema.ForeignKeyOrigin foreign when !projection.Reversed:
                    var original = PrincipalRows(foreign.Key);
                    var originalMatch = MatchForeignKey(foreign.Key, _row, original.Row);
                    _ = Claim(original, originalMatch, false, coordinate, use);

                    return Direct(MySqlGraphProjection.Property(_row, foreign.Dependent), false);
                case GraphPrivateProofSchema.ForeignKeyOrigin foreign:
                    return ReversedForeign(foreign, projection, coordinate, use);

                case GraphPrivateProofSchema.EndpointOrigin:
                    var key = projection.Key!;
                    var component = projection.Component!;

                    if (key.BindingKind is not GraphEndpointBindingKind.PrincipalJoin)
                    {
                        return Direct(
                            MySqlGraphProjection.Component(component, _row),
                            component.Literal is not null);
                    }

                    var principal = Principal(key);
                    var root = PrincipalRows(key);
                    var match = GraphRelationalEndpointMembership.Match(key, principal, _row, root.Row);
                    var principalValue = component.Property is { } mapped
                        ? MySqlGraphProjection.Property(root.Row, mapped)
                        : MySqlGraphProjection.Component(component, root.Row);

                    return Joined(root, match, principalValue, projection.Reversed, coordinate, use);
                default:
                    throw Invalid("The private address agreement lost its closed original use.");
            }
        }

        private Scalar GraphScalar(
            GraphPrivateProofSchema.GraphOrigin graph,
            GraphPrivateProofSchema.AddressProjection projection
        )
        {
            if (graph.Component?.Property?.Metadata is { } mappedGraph
                && _owner
                    .Metadata
                    .GetProperties()
                    .Any(property => ReferenceEquals(property, mappedGraph)))
            {
                return Direct(MySqlGraphProjection.Property(_row, mappedGraph), false);
            }

            var value = graph.Key is null
                ? _graphOperand.UntypedValue
                : _graphOperand
                    .Split(graph.Key)[graph.Component!.Index];

            return Direct(Expression.Constant(value, projection.Origin.Stored.ClrType), true);
        }

        /// <summary>
        /// Joins the reversed foreign-key principal and, for a join-bound opposite, requires one canonical input.
        /// </summary>
        private Scalar ReversedForeign(
            GraphPrivateProofSchema.ForeignKeyOrigin foreign,
            GraphPrivateProofSchema.AddressProjection projection,
            int coordinate,
            int use
        )
        {
            var destination = Principal(foreign.Key);
            var destinationRows = PrincipalRows(foreign.Key);
            var opposite = GraphPrivateProofSchema.Opposite(_actual, foreign.Key);
            var equal = MySqlGraphOriginalIdentity.EqualEndpointObserved(
                _definition,
                destination,
                destination.Key!,
                destinationRows.Row,
                _owner,
                opposite,
                _row,
                _observed);

            var joined = Joined(
                destinationRows,
                equal,
                MySqlGraphProjection.Property(destinationRows.Row, foreign.Principal),
                projection.Reversed,
                coordinate,
                use);

            if (opposite.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                var input = PrincipalRows(opposite);
                var inputMatch = MatchForeignKey(opposite, _row, input.Row);
                var inputCount = Claim(
                    input,
                    inputMatch,
                    true,
                    coordinate,
                    use,
                    canonicalInput: true);

                joined = joined with
                {
                    Valid = Expression.AndAlso(
                        joined.Valid,
                        Expression.Equal(inputCount, Expression.Constant(1L))),
                };
            }

            return joined;
        }

        private Scalar Joined(
            PrincipalQuery root,
            Expression predicate,
            Expression value,
            bool reversed,
            int coordinate,
            int use
        )
        {
            var query = MySqlGraphSourceQuery.Where(root.Query, root.Lambda(predicate));
            var count = Claim(root, predicate, reversed, coordinate, use);
            var complete = Expression.Equal(count, Expression.Constant(1L));
            var mapped = root.Map(value);
            var selected = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Select),
                [query.ElementType, mapped.Type],
                query.Expression,
                Expression.Quote(Expression.Lambda(mapped, root.Carrier)));

            var unique = Expression.Call(typeof(Queryable), nameof(Queryable.Single), [mapped.Type], selected);
            var scalar = Expression.Condition(complete, unique, Expression.Default(mapped.Type));

            return new Scalar(scalar, Expression.AndAlso(complete, NotNull(scalar)), false);
        }

        private Expression Claim(
            PrincipalQuery root,
            Expression predicate,
            bool reversed,
            int coordinate,
            int use,
            bool canonicalInput = false
        )
        {
            var query = MySqlGraphSourceQuery.Where(root.Query, root.Lambda(predicate));
            var count = root.Multiplicity(query);
            _claims.Add(new PrincipalClaim(reversed, coordinate, use, _reads.Count, canonicalInput));
            _reads.Add(count);

            return count;
        }

        private GraphSourceDescriptor Principal(
            GraphKeyDescriptor key
        ) => _definition.Sources.Single(source =>
            source.Path == key.PrincipalSourcePath);

        private PrincipalQuery PrincipalRows(
            GraphKeyDescriptor key
        ) => PrincipalQuery.Observed(_observed(_owner, key), _owner, key);
    }
}
