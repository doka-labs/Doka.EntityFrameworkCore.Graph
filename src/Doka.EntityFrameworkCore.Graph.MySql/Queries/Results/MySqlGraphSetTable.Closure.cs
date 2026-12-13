namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    private const int InspectionPage = 128;

    /// <inheritdoc />
    internal override async Task<bool> TryCloseSelectedAsync(
        long seedCount,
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

        // WHY: The whole graph key and the incident endpoint form a primary prefix when
        // the opposite endpoint comes last. Without the hint MariaDB can scan the entire
        // graph through a secondary index for each frontier row.
        var opposite = direction is GraphTraversalDirection.Forward ? edge.TargetKey! : edge.SourceKey!;
        var index = edge.Metadata.FindPrimaryKey()!.Properties[^1] == opposite.Properties[0].Metadata
            ? Quote("PRIMARY")
            : null;

        var steps = GraphRelationalFactLayout.FrontierProjection(
            this, node, edge, direction, MySqlGraphWriterSourceQuery.IndexHintSql(index, forceIndex: true));

        // WHY: For small seed sets, a short walk can prove completeness even when the
        // disconnected edge population overflows the inspection page.
        var origins = RelationSql(seeds);
        var local = seedCount <= InspectionPage ? origins : null;
        if (!await CanCloseAsync(steps, cancellationToken, local).ConfigureAwait(false))
        {
            return false;
        }

        // WHY: Reference the temporary seed role only once. The repeated relation reads qualified physical
        // originals, avoiding a second open of a MySQL temporary table. UNION bounds cyclic discovery.
        var projection = $$"""
            WITH RECURSIVE dg_walk (dg_origin, dg_destination, dg_direct) AS (
                SELECT seed.K0, step.K0, 1
                FROM ({{origins}}) AS seed
                STRAIGHT_JOIN ({{steps}}) AS step ON step.O0 = seed.K0
                UNION DISTINCT
                SELECT walk.dg_origin, step.K0, 0
                FROM dg_walk AS walk
                STRAIGHT_JOIN ({{steps}}) AS step ON step.O0 = walk.dg_destination
            )
            SELECT dg_origin AS O0, dg_destination AS K0, MAX(dg_direct) AS {{Quote("Direct")}}
            FROM dg_walk
            GROUP BY dg_origin, dg_destination
            """;

        // WHY: AppendSelectAsync checks the server warning count before any subsequent table statement.
        await AppendSelectAsync(target, ["O0", "K0", "Direct"], projection, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <inheritdoc />
    internal override Task<bool> CanCloseSnapshotAsync(
        string steps,
        CancellationToken cancellationToken
    )
    {
        // WHY: The anchor and recursive term both open the same temporary facts. MySQL cannot
        // reopen that table. The forward depth bound also covers the reverse walk, since each
        // distinct predecessor has at least one outgoing step in the captured relation.
        return !_installed
            && Session.RuntimeFacts is { IsMariaDb: true, Capabilities.HasCompleteRecursiveDiagnostics: true }
            ? CanCloseAsync(RelationSql(steps), cancellationToken)
            : Task.FromResult(false);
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
        var page = seeds is null ? string.Empty : $" LIMIT {InspectionPage + 1}";
        var overflow = seeds is null ? string.Empty : ShortWalkProof(seeds, inspection, limit);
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

            complete = await reader.DbDataReader.ReadAsync(cancellationToken).ConfigureAwait(false)
                && reader.DbDataReader.GetInt32(0) == 1;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup.CaptureAsync(reader, failure).ConfigureAwait(false);
        GraphReadCleanup.Throw(failure);
        _context.Validate(cancellationToken);

        return complete;
    }
}
