namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests
{
    private static async Task<(string Table, long Count)[]> ReadDerivedCountsAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(chain.Stage, chain.Assembly);
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        var tables = model.Tables.Where(table => table.Name.StartsWith("MigrationAdjacency", StringComparison.Ordinal));
        var rows = new List<(string Table, long Count)>();
        var sql = context.GetService<ISqlGenerationHelper>();
        await context.Database.OpenConnectionAsync(cancellationToken);

        foreach (var table in tables)
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;

            // WHY: Read only the actual model's provider-delimited private table identifiers. Counts prove
            // the migration lifecycle handles populated derived tables, not merely empty schema objects.
            command.CommandText = $"SELECT COUNT(*) FROM {sql.DelimitIdentifier(table.Name, table.Schema)}";
            var count = await command.ExecuteScalarAsync(cancellationToken);
            rows.Add((table.Name, Convert.ToInt64(count, CultureInfo.InvariantCulture)));
        }

        return rows
            .OrderBy(row => row.Table, StringComparer.Ordinal)
            .ToArray();
    }
}
