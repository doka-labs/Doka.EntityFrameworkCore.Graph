namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    private const int InspectionPage = 128;
    private MySqlGraphParameter? _closureInstant;

    private bool _singleHop;

    /// <summary>Gets the single validated temporal restriction for an ordinary fixed-origin read.</summary>
    internal GraphRelationalIntervalPredicate? EdgeInterval { private get; set; }

    /// <inheritdoc />
    internal override bool HasUniqueDestinations => _singleHop;

    /// <inheritdoc />
    internal override async Task<bool> TryCloseSelectedAsync(
        long seedCount,
        bool singleAnchor,
        bool temporal,
        string seeds,
        string target,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    )
    {
        if (_installed
            || !Session.RuntimeFacts.Capabilities.HasCompleteRecursiveDiagnostics
            || !GraphRelationalFactLayout.Covers(node, edge))
        {
            return false;
        }

        if (ClosureSteps(node, edge, direction, temporal) is not { } steps)
        {
            return false;
        }

        // WHY: For small seed sets, a short walk can prove completeness even when the
        // disconnected edge population overflows the inspection page.
        var origins = RelationSql(seeds);
        var local = seedCount <= InspectionPage
            ? origins
            : null;

        var walk = WalkSql(origins, steps, "step.K0");
        if (!await CanCloseAsync(steps, cancellationToken, local)
            .ConfigureAwait(false))
        {
            if (!singleAnchor
                || local is null
                || !Session.RuntimeFacts.IsMariaDb)
            {
                return false;
            }

            if (!CapturingForWrite
                && seedCount == 1
                && await TryPublishSingleHopAsync(origins, steps, target, cancellationToken)
                    .ConfigureAwait(false))
            {
                return true;
            }

            // WHY: Check the same reachable states when the global proof page overflows.
            // A missing principal or forbidden loop must survive duplicate elimination as NULL.
            // A truncated recursive result cannot prove completeness, even if it looks valid.
            var proof = Session.Descriptor.Rules.AllowSelfLoops
                ? walk
                : WalkSql(origins, steps, "NULLIF(step.K0, step.O0)");

            var check = $$"""{{proof}} SELECT COUNT(*) = COUNT(dg_destination) FROM dg_walk""";

            if (!await ReadProofAsync(check, cancellationToken)
                    .ConfigureAwait(false)
                || !await HasCleanDiagnosticsAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                return false;
            }
        }

        var projection = $$"""
            {{walk}}
            SELECT dg_origin AS O0, dg_destination AS K0, MAX(dg_direct) AS {{Quote("Direct")}}
            FROM dg_walk
            GROUP BY dg_origin, dg_destination
            """;

        if (!CapturingForWrite)
        {
            // WHY: INSERT ... SELECT reads current InnoDB rows even inside RepeatableRead.
            // Keep the proven walk inside the final consistent SELECT. Its original seed
            // stays alive until result disposal. Only mutation captures require a frozen copy.
            RequireRole(target)
                    .CurrentPairs = $$"""
                SELECT dg_pairs.*, 0 AS {{Quote("Sequence")}}{{ScopeColumnsSql()}}
                FROM ({{projection}}) AS dg_pairs
                """;

            return true;
        }

        // WHY: AppendSelectAsync checks the server warning count before any subsequent table statement.
        await AppendSelectAsync(target, ["O0", "K0", "Direct"], projection, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>Builds the frontier step relation, restricted to the requested instant for a temporal read.</summary>
    /// <returns>The step SQL, or <see langword="null" /> when a temporal read cannot be closed natively.</returns>
    private string? ClosureSteps(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        bool temporal
    )
    {
        // WHY: The whole graph key and the incident endpoint form a primary prefix when
        // the opposite endpoint comes last. Without the hint MariaDB can scan the entire
        // graph through a secondary index for each frontier row.
        var opposite = direction is GraphTraversalDirection.Forward
            ? edge.TargetKey!
            : edge.SourceKey!;

        var index = edge.Metadata.FindPrimaryKey()!.Properties[^1] == opposite.Properties[0].Metadata
            ? Quote("PRIMARY")
            : null;

        var steps = GraphRelationalFactLayout.FrontierProjection(
            this,
            node,
            edge,
            direction,
            MySqlGraphWriterSourceQuery.IndexHintSql(index, forceIndex: true));

        if (temporal)
        {
            if (EdgeInterval?.PhysicalBounds() is not { } bounds
                || !Session.Descriptor.Rules.AllowSelfLoops)
            {
                return null;
            }

            // WHY: The admission owner already checked every interval, including disconnected rows.
            // Retain missing destinations even for inactive edges so the ordered integrity check wins.
            var start = Quote(bounds.Start.NativeFacts[0].ColumnName!);
            var end = Quote(bounds.End.NativeFacts[0].ColumnName!);
            var destination = Quote(node.Key!.Components[0].Property!.NativeFacts[0].ColumnName!);
            var alias = direction is GraphTraversalDirection.Forward
                ? "t"
                : "s";

            var name = _parameterPrefix + "asof";
            _closureInstant = new MySqlGraphParameter(
                name,
                bounds.Start.Metadata.GetRelationalTypeMapping(),
                bounds.Instant,
                false);

            steps = $$"""
                {{steps}} AND ({{alias}}.{{destination}} IS NULL
                    OR ((e.{{start}} IS NULL OR e.{{start}} <= @{{name}})
                        AND (e.{{end}} IS NULL OR e.{{end}} > @{{name}})))
                """;
        }

        return steps;
    }

    /// <summary>Proves the first frontier is the entire result without materializing a wide star.</summary>
    private async Task<bool> TryPublishSingleHopAsync(
        string origins,
        string steps,
        string target,
        CancellationToken cancellationToken
    )
    {
        // WHY: A missing destination invalidates the proof. A self-edge necessarily has a second
        // hop back through itself. With one seed and unique physical pairs, all remaining first
        // hops have distinct destinations. Keep both statements in the same consistent read view.
        var first = $$"""
            FROM ({{origins}}) AS seed
            STRAIGHT_JOIN ({{steps}}) AS a ON a.O0 = seed.K0
            """;

        var proof = $$"""
            SELECT NOT EXISTS (
                SELECT 1 {{first}}
                LEFT JOIN ({{steps}}) AS b ON b.O0 = a.K0
                WHERE a.K0 IS NULL OR b.O0 IS NOT NULL
            )
            """;

        if (!await ReadProofAsync(proof, cancellationToken)
                .ConfigureAwait(false)
            || !await HasCleanDiagnosticsAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        RequireRole(target)
                .CurrentPairs = $$"""
            SELECT seed.K0 AS O0, a.K0, 1 AS {{Quote("Direct")}}{{ScopeColumnsSql()}} {{first}}
            """;

        _singleHop = true;

        return true;
    }

    // WHY: Each statement opens the temporary seeds only once. The repeated relation
    // references physical originals. UNION bounds cyclic discovery for each origin.
    private static string WalkSql(
        string origins,
        string steps,
        string destination
    ) => $$"""
        WITH RECURSIVE dg_walk (dg_origin, dg_destination, dg_direct) AS (
            SELECT seed.K0, {{destination}}, 1
            FROM ({{origins}}) AS seed
            STRAIGHT_JOIN ({{steps}}) AS step ON step.O0 = seed.K0
            UNION DISTINCT
            SELECT walk.dg_origin, {{destination}}, 0
            FROM dg_walk AS walk
            STRAIGHT_JOIN ({{steps}}) AS step ON step.O0 = walk.dg_destination
        )
        """;

    /// <inheritdoc />
    internal override Task<bool> CanCloseSnapshotAsync(
        string steps,
        CancellationToken cancellationToken
    )
    {
        // WHY: The anchor and recursive term both open the same temporary facts. MySQL cannot
        // reopen that table. The forward depth bound also covers the reverse walk, since each
        // distinct predecessor has at least one outgoing step in the captured relation.
        if (_installed
            || Session.RuntimeFacts is not { IsMariaDb: true, Capabilities.HasCompleteRecursiveDiagnostics: true })
        {
            return Task.FromResult(false);
        }

        var role = RequireRole(steps);
        if (role.PairProjection is null
            && role.ComparisonPairs is null)
        {
            return CanCloseAsync(ComparisonSql(steps), cancellationToken);
        }

        // WHY: Both private captures already checked the complete relation for unresolved
        // endpoints and forbidden loops. The walk starts at changed sources only, so counting
        // every origin of the instance would refuse a short walk in a large graph. The recursive
        // statement lifts the limit for itself. A Host value below the server default is a
        // deliberate restriction and keeps the iterative search.
        return ReadProofAsync(
            $"SELECT @@session.max_recursive_iterations >= {MySqlGraphExactSort.DefaultRecursionLimit}",
            cancellationToken);
    }

    /// <summary>Proves the current session can cover every nonterminal state without truncating recursion.</summary>
    private Task<bool> CanCloseAsync(
        string inspection,
        CancellationToken cancellationToken,
        string? seeds = null
    )
    {
        var limit = Session.RuntimeFacts.IsMariaDb
            ? "@@session.max_recursive_iterations"
            : "@@session.cte_max_recursion_depth";

        var self = Session.Descriptor.Rules.AllowSelfLoops
            ? "1 = 1"
            : "COUNT(CASE WHEN O0 = K0 THEN 1 END) = 0";

        // WHY: Only nodes with outgoing arcs can extend a walk. Each has at most two states per
        // origin (direct and indirect). Reserve extra rounds for the anchor, a sink and exhaustion.
        // On any unresolved principal or forbidden loop, the normal frontier handles only reachable rows.
        var page = seeds is null
            ? string.Empty
            : $" LIMIT {InspectionPage + 1}";

        var overflow = seeds is null
            ? string.Empty
            : ShortWalkProof(seeds, inspection, limit);

        var sql = $$"""
            SELECT CASE {{overflow}}
                WHEN COUNT(*) = COUNT(O0) AND COUNT(*) = COUNT(K0)
                    AND {{self}} AND {{limit}} >= 2 * COUNT(DISTINCT O0) + 3 THEN 1 ELSE 0 END
            FROM ({{inspection}}{{page}}) AS dg_inspection
            """;

        return ReadProofAsync(sql, cancellationToken);
    }

    /// <summary>Proves a bounded shallow walk is complete independently of disconnected steps.</summary>
    private static string ShortWalkProof(
        string seeds,
        string steps,
        string limit
    )
    {
        // WHY: An exhausted second hop rules out cycles and forbidden loops. Missing destinations,
        // a third hop or an incomplete proof page must fall back to the ordered frontier. Seven
        // rounds conservatively cover two expanding levels under the same two-state bound.
        return $$"""
            WHEN COUNT(*) > {{InspectionPage}} THEN (
                SELECT CASE WHEN {{limit}} >= 7 AND COUNT(*) <= {{InspectionPage}} AND COUNT(invalid) = 0
                    THEN 1 ELSE 0 END
                FROM (
                    SELECT CASE WHEN a.K0 IS NULL OR (b.O0 IS NOT NULL AND b.K0 IS NULL)
                        OR c.O0 IS NOT NULL THEN 1 END AS invalid
                    FROM ({{seeds}}) AS seed
                    STRAIGHT_JOIN ({{steps}}) AS a ON a.O0 = seed.K0
                    LEFT JOIN ({{steps}}) AS b ON b.O0 = a.K0
                    LEFT JOIN ({{steps}}) AS c ON c.O0 = b.K0
                    LIMIT {{InspectionPage + 1}}
                ) AS dg_short_walk
            )
            """;
    }

    private async Task<bool> ReadProofAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var complete = false;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, sql, ScopeParameters(), cancellationToken)
                .ConfigureAwait(false);

            complete = await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                && reader.DbDataReader.GetInt32(0) == 1;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        _context.Validate(cancellationToken);

        return complete;
    }
}
