namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWorksetQuery
{
    private sealed partial class Cursor<TGraphKey, TNodeKey, TEdgeKey>
    {
        private void RequireNoCandidate(
            bool exists
        )
        {
            if (!exists)
            {
                return;
            }

            if (_session.Execution.RemainingTransitions is 0)
            {
                _session.Execution.AcquireTransition();
            }

            throw _session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        /// <summary>Projects only stable Current anchors and original physical locators for bounded demand.</summary>
        private IQueryable<MySqlGraphWorksetCandidate> CreateCandidateQuery(
            IQueryable joined,
            ParameterExpression row,
            Expression original,
            IReadOnlyList<IProperty> locator,
            Expression sequence
        )
        {
            var candidate = Expression.New(
                typeof(MySqlGraphWorksetCandidate)
                    .GetConstructors()
                    .Single(),
                sequence,
                MySqlGraphProjection.Locator(original, locator));

            var candidatesQuery = MySqlGraphSourceQuery.Select<MySqlGraphWorksetCandidate>(
                joined,
                Expression.Lambda(candidate, row));

            if (_address is null)
            {
                candidatesQuery = candidatesQuery.Skip(_offset);
            }

            return candidatesQuery;
        }

        /// <summary>Selects the charged original addresses without moving admission ahead of candidate work.</summary>
        private static Expression SelectCandidateAddresses(
            Expression sequence,
            Expression original,
            IReadOnlyList<IProperty> locator,
            MySqlGraphRows<MySqlGraphWorksetCandidate> candidates
        )
        {
            Expression selected = Expression.Constant(false);

            for (var index = 0; index < candidates.Count; index++)
            {
                var address = candidates[index];
                Expression match = Expression.Equal(
                    sequence,
                    MySqlGraphProjection.Parameter(address.Sequence, typeof(long)));

                for (var component = 0; component < locator.Count; component++)
                {
                    match = Expression.AndAlso(
                        match,
                        MySqlGraphProjection.Equal(
                            MySqlGraphProjection.Property(original, locator[component]),
                            MySqlGraphProjection.Parameter(
                                address.Locator[component],
                                locator[component].ClrType)));
                }

                selected = Expression.OrElse(selected, match);
            }

            return selected;
        }

        /// <summary>Validates physical endpoint claims and Current anchors before exposing traversal arcs.</summary>
        private void AppendAdmittedRows(
            GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
            MySqlGraphRows<MySqlGraphWorksetEdgeRow<TNodeKey>> admitted
        )
        {
            for (var index = 0; index < admitted.Count; index++)
            {
                var value = admitted[index];
                var arc = value.Edge;

                if (!arc.SourceExists
                    || !arc.TargetExists)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.EndpointIntegrityViolation,
                        "A candidate edge has no scoped participating endpoint.");
                }

                if (arc.SourceClaims != 1
                    || arc.TargetClaims != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.SourceIdentityConflict,
                        "A candidate endpoint resolves to conflicting original node claims.");
                }

                var anchor = _workset.Compose(value.Anchor);
                var key = arc is MySqlGraphEdgeRow<TNodeKey, TEdgeKey> multi
                    ? multi.Key
                    : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(
                        arc.Source,
                        arc.Target,
                        arc.Kind);

                var reversed = arc.Kind is EdgeKind.Directed
                    ? _direction is GraphTraversalDirection.Reverse
                    : !_source.NodeComparer.Equals(anchor, arc.Source);

                batch.Append(
                    reversed
                        ? arc.Source
                        : arc.Target,
                    key,
                    arc.Kind,
                    reversed,
                    reversed
                        ? arc.SourceAdmitted
                        : arc.TargetAdmitted,
                    arc.EdgeAdmitted,
                    true);

                // WHY: GraphArc has no anchor field; validate the real Current identity before returning it.
                GraphArcRules.Admit(
                    _source.Rules,
                    _source.NodeComparer,
                    anchor,
                    _direction,
                    in batch[^1],
                    _session.Execution);
            }
        }
    }
}
