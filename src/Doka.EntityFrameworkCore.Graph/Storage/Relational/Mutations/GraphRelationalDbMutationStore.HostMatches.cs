namespace Doka.EntityFrameworkCore.Graph;

// WHY: The Host claim dictionaries contain heterogeneous mapped CLR values.
internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override async ValueTask<bool[]> MatchPageAsync(
        IReadOnlyList<(GraphRelationalMutationRow Row, IReadOnlyDictionary<IProperty, object?> Claims)> matches,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var results = new bool[matches.Count];
        var start = 0;

        while (start < matches.Count)
        {
            var command = Lease.CreateCommand(string.Empty, cancellationToken);
            await using var disposal = command.ConfigureAwait(false);
            var fields = new StringBuilder();
            var end = start;

            // WHY: Return a separate decision for each complete native predicate, even if locators overlap.
            // Keep each command below the portable parameter ceiling. A single wide match keeps its old shape.
            while (end < matches.Count)
            {
                var (row, claims) = matches[end];
                RequireSource(row.Source);
                var table = Table(row.Source);

                if (end > start
                    && command.Parameters.Count + table.Locator.Count + claims.Count > 900)
                {
                    break;
                }

                if (end > start)
                {
                    fields.Append(", ");
                }

                fields.Append(
                    CultureInfo.InvariantCulture,
                    $$"""CASE WHEN EXISTS (SELECT 1 FROM {{table.Address}} WHERE """);

                if (!ClaimsIncludeAddress(table, row, claims))
                {
                    fields.Append(table.Match(command, table.AddressValues(row)));
                    fields.Append(" AND ");
                }

                fields.Append(table.Match(command, claims));
                fields.Append(") THEN 1 ELSE 0 END");

                end++;
            }

            command.CommandText = $$"""SELECT {{fields}}""";
            var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            await using var readerDisposal = reader.ConfigureAwait(false);

            if (!await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.FieldCount != end - start)
            {
                throw Invariant("A Host comparison page lost its native result shape.");
            }

            for (var index = start; index < end; index++)
            {
                results[index] = Convert.ToInt64(reader.GetValue(index - start), CultureInfo.InvariantCulture) == 1;
            }

            Validate(cancellationToken);
            start = end;
        }

        return results;
    }

    /// <summary>Omits duplicate parameters only for identical unconverted native locator operands.</summary>
    private static bool ClaimsIncludeAddress(
        GraphRelationalMutationTable table,
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> claims
    )
    {
        // WHY: Every locator column must still participate in the database predicate. Matching string aliases,
        // conversions and noncanonical numeric representations must keep both original comparisons.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < table.Locator.Count; index++)
        {
            var property = table.Locator[index];

            if (!claims.TryGetValue(property, out var value)
                || value is not (string or long or int or Guid)
                || !Equals(value, row.Value(property))
                || property.GetRelationalTypeMapping()
                    .Converter is not null)
            {
                return false;
            }
        }

        return true;
    }
}
