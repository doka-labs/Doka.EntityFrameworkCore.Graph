namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds an existence-only native frontier with at most two distinct origins per node.</summary>
/// <remarks>
/// Any two distinct origins suffice: at least one differs from the observed node, preserving the
/// per-origin self-pair exclusion. Propagating those representatives retains exact existential reachability.
/// Full pair-producing operations never consume this reduction.
/// </remarks>
internal static class GraphResultOriginLimit
{
    internal static string From(
        string source,
        string known,
        IReadOnlyList<string> identity,
        Func<string, string> quote
    )
    {
        if (identity.Count == 0
            || identity.Count % 2 != 0)
        {
            throw new InvalidOperationException("Existential origin reduction requires a complete O/K tuple.");
        }

        var arity = identity.Count / 2;
        var candidate = quote("originCandidate");
        var visited = quote("originKnown");
        var grouped = quote("originGroups");
        var keys = identity
            .Select(column => candidate + "." + quote(column))
            .ToArray();

        var sameNode = string.Join(
            " AND ",
            identity
                .Skip(arity)
                .Select(column =>
                    visited + "." + quote(column) + " = " + candidate + "." + quote(column)));

        var sameOrigin = string.Join(
            " AND ",
            identity
                .Take(arity)
                .Select(column =>
                    visited + "." + quote(column) + " = " + candidate + "." + quote(column)));

        var count = "COUNT(DISTINCT " + visited + "." + quote("Sequence") + ")";
        var groups = "SELECT "
            + string.Join(", ", keys)
            + ", MAX("
            + candidate
            + "."
            + quote("Direct")
            + ") AS "
            + quote("Direct")
            + ", "
            + count
            + " AS "
            + quote("KnownOrigins")
            + " FROM ("
            + source
            + ") AS "
            + candidate
            + " LEFT JOIN ("
            + known
            + ") AS "
            + visited
            + " ON "
            + sameNode
            + " GROUP BY "
            + string.Join(", ", keys)
            + " HAVING "
            + count
            + " < 2 AND MAX(CASE WHEN "
            + sameOrigin
            + " THEN 1 ELSE 0 END) = 0";

        var partition = identity
            .Skip(arity)
            .Select(column => grouped + "." + quote(column));

        var order = identity
            .Take(arity)
            .Select(column => grouped + "." + quote(column));

        // WHY: Each physical role occurs only once, including the retained relation. MySQL cannot
        // reopen one TEMP table through separate anti-existence and origin-count subqueries.
        return "(SELECT "
            + grouped
            + ".*, ROW_NUMBER() OVER (PARTITION BY "
            + string.Join(", ", partition)
            + " ORDER BY "
            + string.Join(", ", order)
            + ") AS "
            + quote("OriginRank")
            + " FROM ("
            + groups
            + ") AS "
            + grouped
            + ") AS "
            + quote("candidate");
    }

    internal static string Predicate(
        Func<string, string> quote
    ) => " WHERE "
        + quote("candidate")
        + "."
        + quote("OriginRank")
        + " <= 2 - "
        + quote("candidate")
        + "."
        + quote("KnownOrigins");
}
