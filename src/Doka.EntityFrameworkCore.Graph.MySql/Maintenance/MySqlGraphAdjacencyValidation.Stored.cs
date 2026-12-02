namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async Task InspectStoredAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var roles = scope.Protection.Descriptor.Adjacency!.Tables;
        using var membership = new Membership(scope, generation);

        // WHY: Report roles validation issues in traversal order through the existing bounded collector.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
        {
            var role = roles[roleIndex].Role;

            if (role is GraphAdjacencyTableRole.Scope or GraphAdjacencyTableRole.Generation)
            {
                continue;
            }

            using var cursor = new RoleCursor(scope, generation, role);

            while (true)
            {
                using var page = await cursor
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (page is null
                    || page.Count == 0)
                {
                    break;
                }

                var locator = cursor.Table.Metadata.FindPrimaryKey()!.Properties;
                var candidates = PageCandidates(page, cursor.Table, locator);
                var root = MySqlGraphSourceQuery.Addresses(cursor.CurrentQuery(), locator, candidates);
                var flags = StoredFlags(root, membership, role, cursor.Table);

                using var answers = await MySqlGraphRows<bool[]>
                    .ReadAsync(
                        flags,
                        scope.Protection.Frame.Execution,
                        page.Count,
                        scope.Protection.Frame.Lease,
                        cancellationToken)
                    .ConfigureAwait(false);

                ReportFlags(collector, answers, page.Count);
            }
        }
    }

    // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static MySqlGraphCandidate[] PageCandidates(
        MySqlGraphRows<object?[]> page,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> locator
    )
    {
        var candidates = new MySqlGraphCandidate[page.Count];

        for (var rowIndex = 0; rowIndex < page.Count; rowIndex++)
        {
            var values = new object?[locator.Count];

            for (var component = 0; component < values.Length; component++)
            {
                values[component] = page[rowIndex][Array.IndexOf(table.Properties, locator[component])];
            }

            candidates[rowIndex] = new MySqlGraphCandidate(values);
        }

        return candidates;
    }

    /// <summary>
    /// Projects whether each stored row has a current source and, for compact maps, a usable identity.
    /// </summary>
    private static IQueryable<bool[]> StoredFlags(
        IQueryable root,
        Membership membership,
        GraphAdjacencyTableRole role,
        MySqlGraphMutationTable table
    )
    {
        var parameter = Expression.Parameter(root.ElementType, "stored");
        var present = membership.Present(
            role,
            table,
            property => MySqlGraphProjection.Property(parameter, property));

        Expression positive = Expression.Constant(true);

        if (role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal)
        {
            var identity = table.Property(
                role is GraphAdjacencyTableRole.CompactNode
                    ? "Node"
                    : "Original");

            var value = MySqlGraphProjection.Property(parameter, identity);
            positive = Expression.GreaterThan(value, Expression.Constant(0UL, value.Type));
        }

        // WHY: The stored role remains a native query row. Literal family coordinates
        // compare against real mapped columns, never a CLR-folded constant-to-parameter test.
        return MySqlGraphSourceQuery.Select<bool[]>(
            root,
            Expression.Lambda(
                Expression.NewArrayInit(typeof(bool), present, positive),
                parameter));
    }

    private static void ReportFlags<TGraphKey, TNodeKey, TEdgeKey>(
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        MySqlGraphRows<bool[]>? answers,

        // WHY: The stored page size is the exact number of native inspection answers expected.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int count
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (answers is null
            || answers.Count != count)
        {
            throw Invalid("A protected stored page lost its complete native inspection correspondence.");
        }

        for (var answer = 0; answer < answers.Count; answer++)
        {
            if (!answers[answer][0])
            {
                collector.Add(
                    GraphValidationCode.DerivedState,
                    "A stored derived row has no matching current participating authoritative source.");
            }

            if (!answers[answer][1])
            {
                collector.Add(
                    GraphValidationCode.DerivedState,
                    "A stored compact mapping has a nonpositive usable identity.");
            }
        }
    }
}
