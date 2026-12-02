namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyRebuildTests
{
    /// <summary>Captures actual schema SQL, FK mappings and native InnoDB details for every selected layout.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task EnsureCreatedAsync_ActualAdjacencyDdl_PreservesCompleteNativeForeignKeyColumnCoherence(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = MaintenanceFixture.CreateUninitializedContext(database, layout, named);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var script = context.Database.GenerateCreateScript();
        _output.WriteLine(script);
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        foreach (var entity in model.GetEntityTypes())
        {
            var store = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                var principalStore = StoreObjectIdentifier.Create(
                    foreignKey.PrincipalEntityType,
                    StoreObjectType.Table);

                for (var index = 0; index < foreignKey.Properties.Count; index++)
                {
                    var from = foreignKey.Properties[index];
                    var to = foreignKey.PrincipalKey.Properties[index];
                    _output.WriteLine(
                        "FK "
                        + entity.GetTableName()
                        + "."
                        + from.Name
                        + " -> "
                        + foreignKey.PrincipalEntityType.GetTableName()
                        + "."
                        + to.Name
                        + ": "
                        + from.GetColumnType()
                        + "/"
                        + from.GetRelationalTypeMapping()
                            .StoreType
                        + "/"
                        + from.GetMaxLength()
                        + "/"
                        + (store is { } actual
                            ? from.GetCollation(actual)
                            : null)
                        + " => "
                        + to.GetColumnType()
                        + "/"
                        + to.GetRelationalTypeMapping()
                            .StoreType
                        + "/"
                        + to.GetMaxLength()
                        + "/"
                        + (principalStore is { } targetStore
                            ? to.GetCollation(targetStore)
                            : null));
                }
            }
        }

        await database.NativeLockObservationGate.WaitAsync(cancellationToken);
        Exception? failure;

        try
        {
            // Act
            failure = await Record.ExceptionAsync(() => context.Database.EnsureCreatedAsync(cancellationToken));

            if (failure is not null)
            {
                try
                {
                    await using var status = context
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    status.CommandText = "SHOW ENGINE INNODB STATUS";
                    await using var reader = await status.ExecuteReaderAsync(cancellationToken);

                    while (await reader.ReadAsync(cancellationToken))
                    {
                        _output.WriteLine("INNODB " + reader.GetString(2));
                    }
                }
                catch (Exception diagnosticFailure)
                {
                    _output.WriteLine("Native diagnostic failed: " + diagnosticFailure);
                }

                await using var columns = context
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                columns.CommandText = """
                SELECT TABLE_NAME, COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE, COALESCE(CHARACTER_SET_NAME, ''),
                COALESCE(COLLATION_NAME, '') FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()
                ORDER BY TABLE_NAME, ORDINAL_POSITION
                """;

                await using var actualColumns = await columns.ExecuteReaderAsync(cancellationToken);

                while (await actualColumns.ReadAsync(cancellationToken))
                {
                    _output.WriteLine(
                        "COLUMN "
                        + string.Join(
                            " | ",
                            Enumerable
                                .Range(0, 6)

                                // WHY: string.Join consumes this projection while the native column reader is still
                                // open.
                                // ReSharper disable once AccessToDisposedClosure
                                .Select(actualColumns.GetString)));
                }
            }
        }
        finally
        {
            database.NativeLockObservationGate.Release();
        }

        // Assert
        Assert.Null(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
