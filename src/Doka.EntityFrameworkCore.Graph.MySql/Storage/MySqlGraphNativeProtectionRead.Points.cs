namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNativeProtectionRead
{
    /// <summary>Reads complete-PK groups on an acquired range without truncating match evidence.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenPointsAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        MySqlGraphNativeLocator locator,
        IReadOnlyList<IProperty> projection,
        Prefix prefix,
        IReadOnlyList<MySqlGraphPhysicalSource.PointGroup> groups,
        CancellationToken cancellationToken
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            locator.RequireCurrent(scope, table);

            if (projection.Count == 0
                || projection.Any(property => !table.Properties.Contains(property)))
            {
                throw Invariant("A native point result requires its actual mapped scalar projection.");
            }

            List<MySqlGraphParameter> parameters = [];
            var predicate = prefix.Match(scope, table, parameters, "p");

            var index = scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier("PRIMARY");

            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var selected = MySqlGraphWriterSourceQuery.SelectPointSql(
                table,
                projection,
                groups,
                parameters,
                index,
                forceIndex);

            var sql = selected
                .Sql
                .Append(" WHERE (")
                .Append(predicate)
                .Append(") AND ")
                .Append(selected.Predicate);

            if (table.Metadata.FindDiscriminatorProperty() is { } discriminator)
            {
                var intrinsic = new Dictionary<IProperty, object?>
                {
                    [discriminator] = MySqlGraphProjection.Snapshot(
                        discriminator,
                        table.Metadata.GetDiscriminatorValue()),
                };

                sql
                    .Append(" AND (")
                    .Append(table.Match(intrinsic, parameters, "p"))
                    .Append(')');
            }

            var primary = table.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("The qualified native point source lost its actual primary-key metadata.");

            var repeatedSlots = (long)primary.Count
                * groups.Sum(group => group.Reverse is null
                    ? 1
                    : 2);

            // WHY: A named point slot is reused in SELECT and WHERE. Native preparation can
            // expand those references into separate positional inputs even though values are sealed once.
            if (parameters.Count + repeatedSlots > ushort.MaxValue)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The complete point lookup exceeds the native parameter ceiling.");
            }

            sql
                .Append(" ORDER BY ")
                .AppendJoin(", ", primary.Select(property => table.Column(property, "p")))
                .Append(" FOR UPDATE");

            return await read
                .DispatchAsync(sql.ToString(), parameters, cancellationToken, sorted: true)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    private static Dictionary<IProperty, object?> Snapshot(
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var result = new Dictionary<IProperty, object?>(values.Count);

        foreach (var (property, value) in values)
        {
            result.Add(property, MySqlGraphNativeParameter.SnapshotMappedValue(property, value));
        }

        return result;
    }
}
