namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests
{
    private static void AssertCurrentSchema(
        string target,
        string[] catalog,
        GraphMigrationContext context,
        bool hasPendingModelChanges
    )
    {
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        foreach (var table in model.Tables)
        {
            Assert.Contains(
                catalog,
                row => row == $"table|{table.Name}"
                    || row.StartsWith($"table|{table.Name}|", StringComparison.Ordinal));

            foreach (var index in table.Indexes)
            {
                var prefix = $"index|{table.Name}|{index.Name}|";
                var actual = catalog
                    .Where(row => row.StartsWith(prefix, StringComparison.Ordinal))
                    .ToArray();

                var expected = index.Columns.Select((column, ordinal)
                    => FormattableString.Invariant($"{prefix}{(index.IsUnique ? 1 : 0)}|{ordinal + 1}|{column.Name}"));

                Assert.Equal(expected.Order(StringComparer.Ordinal), actual);
            }

            foreach (var foreignKey in table.ForeignKeyConstraints)
            {
                // WHY: SQLite exposes an engine-local FK ordinal instead of the declared constraint name.
                // Compare its full ordered relationship coordinates while retaining native names elsewhere.
                var principal = foreignKey.PrincipalTable.Name;
                var expected = foreignKey
                    .Columns
                    .Select((column, ordinal) => FormattableString.Invariant(
                        $"{ordinal + 1}|{column.Name}|{principal}|{foreignKey.PrincipalColumns[ordinal].Name}"))
                    .Order(StringComparer.Ordinal)
                    .ToArray();

                var prefix = $"foreign|{table.Name}|";
                var actual = catalog.Where(row => row.StartsWith(prefix, StringComparison.Ordinal));

                if (!target.StartsWith("sqlite", StringComparison.Ordinal))
                {
                    actual = actual.Where(row => row.StartsWith(
                        prefix + foreignKey.Name + "|",
                        StringComparison.Ordinal));
                }

                var relationships = actual
                    .Select(row => row.Split('|'))
                    .GroupBy(fields => fields[2], StringComparer.Ordinal)
                    .Select(group => group
                        .Select(fields => string.Join('|', fields.Skip(3)))
                        .Order(StringComparer.Ordinal)
                        .ToArray())
                    .ToArray();

                Assert.Contains(relationships, coordinates => coordinates.SequenceEqual(expected));
            }
        }

        Assert.Contains(model.Tables, table => table.Name == "MigrationNodeProofs");
        Assert.Contains(model.Tables, table => table.Name.StartsWith("MigrationAdjacency", StringComparison.Ordinal));
        Assert.Contains(model.Tables, table => table.Name.StartsWith("MigrationWork", StringComparison.Ordinal));
        Assert.False(hasPendingModelChanges);
    }
}
