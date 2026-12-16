namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    internal bool SupportsRecursiveClosure => _dialect.SupportsRecursiveClosure && !Installed;

    /// <summary>Gets whether one join term can read a subquery that depends on the preceding row.</summary>
    internal bool SupportsLateralJoin => _dialect.SupportsLateralJoin;

    /// <summary>Closes an already validated complete directed relation under native coordinate equality.</summary>
    internal Task CloseAsync(
        string steps,
        string target,
        string? seeds,
        IReadOnlyList<string> pairs,
        CancellationToken cancellationToken
    )
    {
        var role = Require(target);
        var arity = pairs.Count / 2;
        var origins = pairs
            .Take(arity)
            .Select(Quote)
            .ToArray();

        var destinations = pairs
            .Skip(arity)
            .Select(Quote)
            .ToArray();

        var keys = string.Join(", ", origins.Concat(destinations));
        var direct = Quote("Direct");
        var join = string.Join(" AND ", destinations.Select((key, index) => $"r.{key} = s.{origins[index]}"));
        var next = string.Join(
            ", ",
            origins
                .Select(key => $"r.{key}")
                .Concat(destinations.Select(key => $"s.{key}")));

        var reflexive = seeds is null
            ? ""
            : $$"""UNION ALL SELECT {{keys}}, 0 FROM ({{RelationSql(seeds)}}) AS seed""";

        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{keys}})""";
        var columns = PrefixColumns()
            .Concat(CompleteColumns(pairs))
            .Select(Quote);

        // WHY: UNION bounds each pair to two states even through cycles. The direct witness survives
        // alternative longer paths. Optional zero-hop seeds participate only in the final aggregation.
        return ExecuteChangedAsync(
            $$"""
            INSERT INTO {{target}} ({{string.Join(", ", columns)}})
            WITH RECURSIVE reach ({{keys}}, {{direct}}) AS (
                SELECT {{keys}}, 1 FROM ({{RelationSql(steps)}}) AS first_step
                UNION
                SELECT {{next}}, 0 FROM reach AS r JOIN ({{RelationSql(steps)}}) AS s ON {{join}}
            )
            SELECT {{string.Join(", ", PrefixValues(sequence))}}, {{keys}}, MAX({{direct}}), 0, 0, 0
            FROM (SELECT * FROM reach {{reflexive}}) AS hits
            GROUP BY {{keys}}
            """,
            ScopeParameters(),
            new GraphRelationalWorkspacePopulation(target, ScopePredicate(), long.MaxValue, role.Count, true),
            count =>
            {
                if (count < 0)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "The native recursive closure returned an unknown row count.");
                }

                _execution.Retain(count);
                _retained = checked(_retained + count);
                role.Sequence = role.Count = count;
            },
            cancellationToken);
    }
}
