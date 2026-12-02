namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCoordinateQualificationTests
{
    private async Task<CoordinateRun> OpenAsync(
        string target,
        Action<ModelBuilder> configure,
        string? drift,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var context = database.CreateContext();

        if (drift is not null)
        {
            await DropForeignKeysAsync(context, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(drift, cancellationToken);
        }

        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeCompositeGraph));
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var local = node.Key!.Components.Single(component => component.Property?.Metadata.Name == "Local");
        var kind = node.Key.Components.Single(component => component.Property?.Metadata.Name == "Kind");
        var session = (GraphRelationalCoordinateReadSession)await MySqlGraphNodeIndexReadPlatform.Instance
            .OpenSessionAsync(
                binding,
                new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
                cancellationToken);

        return new CoordinateRun(
            database,
            context,
            transaction,
            session,
            binding,
            local,
            kind);
    }

    // WHY: A column referenced by a foreign key cannot change its type on MariaDB, even with checks off; the drift
    // these cases model is a column change made after the constraints were removed.
    private static async Task DropForeignKeysAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        List<(string Table, string Name)> constraints = [];
        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
            command.CommandText = """
            SELECT TABLE_NAME, CONSTRAINT_NAME FROM information_schema.REFERENTIAL_CONSTRAINTS
            WHERE CONSTRAINT_SCHEMA = DATABASE()
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                constraints.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var sql = context.GetService<ISqlGenerationHelper>();

        foreach (var (table, name) in constraints)
        {
            var statement = "ALTER TABLE "
                + sql.DelimitIdentifier(table)
                + " DROP FOREIGN KEY "
                + sql.DelimitIdentifier(name);

            await context.Database.ExecuteSqlRawAsync(statement, cancellationToken);
        }
    }
}
