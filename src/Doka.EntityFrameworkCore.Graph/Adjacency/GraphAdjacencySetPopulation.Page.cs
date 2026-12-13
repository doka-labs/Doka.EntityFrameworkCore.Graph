namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphAdjacencySetPopulation
{
    /// <summary>Binds the exact original identities selected by the protected missing-witness cursor.</summary>
    internal string PageSelection(
        int count,
        Func<int, IProperty, string> bind
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, GraphAdjacencyMaintenance.OnlineBatchSize);
        var columns = new string[Coordinates.Length];

        for (var key = 0; key < Coordinates.Length; key++)
        {
            columns[key] = Column(OriginalSource.Metadata, Coordinates[key], "dg_original");
        }

        // WHY: Reuse the delimited identifiers and emit into one buffer for the whole protected page.
        var predicate = new StringBuilder(" AND (");

        for (var index = 0; index < count; index++)
        {
            predicate.Append(
                index == 0
                    ? "("
                    : " OR (");

            for (var key = 0; key < Coordinates.Length; key++)
            {
                if (key != 0)
                {
                    predicate.Append(" AND ");
                }

                predicate
                    .Append(columns[key])
                    .Append(" = ")
                    .Append(bind(index, Coordinates[key]));
            }

            predicate.Append(')');
        }

        var allowed = _definition.AllowSelfEdges
            ? string.Empty
            : $"""
             AND {Column(OriginalSource.Metadata, _from, "dg_original")} <>
            {Column(OriginalSource.Metadata, _to, "dg_original")}
            """;

        return predicate
            .Append(')')
            .Append(allowed)
            .ToString();
    }

    /// <summary>Returns stored locators matching every expected witness on the page.</summary>
    internal string PageReadbackSql(
        GraphAdjacencyTableRole role,
        string scope,
        string generation,
        string selection
    )
    {
        var metadata = Metadata(role);
        var keys = metadata.FindPrimaryKey()!.Properties
            .Select(property => Column(metadata, property, "dg_stored"));

        // WHY: The native primary key fixes one expected row per selected original. Matching all columns
        // rejects an AFTER trigger that kept the locator but changed the orientation or a witness.
        return $"""
            SELECT {string.Join(", ", keys)}
            FROM ({ExpectedSql(role, scope, generation, selection)}) {Quote("dg_expected")}
            JOIN {Address(metadata)} {Quote("dg_stored")} ON {EqualColumns(metadata)}{LockClause}
            """;
    }
}
