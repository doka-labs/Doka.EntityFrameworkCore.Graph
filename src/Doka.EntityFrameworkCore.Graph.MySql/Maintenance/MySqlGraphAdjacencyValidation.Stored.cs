namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask InspectStoredAsync<TGraphKey, TNodeKey, TEdgeKey>(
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

                var candidates = new MySqlGraphCandidate[page.Count];
                var locator = cursor.Table.Metadata.FindPrimaryKey()!.Properties;

                for (var rowIndex = 0; rowIndex < page.Count; rowIndex++)
                {
                    var values = new object?[locator.Count];

                    for (var component = 0; component < values.Length; component++)
                    {
                        values[component] = page[rowIndex][Array.IndexOf(cursor.Table.Properties, locator[component])];
                    }

                    candidates[rowIndex] = new MySqlGraphCandidate(values);
                }

                var root = MySqlGraphSourceQuery.Addresses(cursor.CurrentQuery(), locator, candidates);
                var parameter = Expression.Parameter(root.ElementType, "stored");
                var present = membership.Present(
                    role,
                    cursor.Table,
                    property => MySqlGraphProjection.Property(parameter, property));

                Expression positive = Expression.Constant(true);

                if (role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal)
                {
                    var identity = cursor.Table.Property(
                        role is GraphAdjacencyTableRole.CompactNode
                            ? "Node"
                            : "Original");

                    var value = MySqlGraphProjection.Property(parameter, identity);
                    positive = Expression.GreaterThan(value, Expression.Constant(0UL, value.Type));
                }

                // WHY: The stored role remains a native query row. Literal family coordinates
                // compare against real mapped columns, never a CLR-folded constant-to-parameter test.
                var flags = MySqlGraphSourceQuery.Select<bool[]>(
                    root,
                    Expression.Lambda(
                        Expression.NewArrayInit(typeof(bool), present, positive),
                        parameter));

                using var answers = await MySqlGraphRows<bool[]>
                    .ReadAsync(
                        flags,
                        scope.Protection.Frame.Execution,
                        page.Count,
                        scope.Protection.Frame.Lease,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (answers is null
                    || answers.Count != page.Count)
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
    }
}
