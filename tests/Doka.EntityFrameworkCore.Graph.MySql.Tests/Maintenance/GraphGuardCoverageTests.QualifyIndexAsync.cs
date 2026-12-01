namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Synthetic catalog rows and nonunique modeled locators cannot certify native paging.</summary>
    [Theory]
    [MemberData(nameof(NativeIndexAuthorities))]
    public async Task QualifyIndexAsync_NativeIndexAuthority_RequiresActualPrefixAndCompleteUniquePrimary(
        string target,
        bool primary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var forged = new SyntheticIndexColumns();
        await using var context = database.CreateContext(
            interceptor: primary
                ? null
                : forged);

        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(LiteralGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var graph = source.GraphKey!.Properties.Single()
            .Metadata;

        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(source.Metadata, helper);

        if (primary)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""CREATE INDEX `Maint_TestLocator` ON {{table.Address}} (`StorageId`)""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{table.Address}} DROP PRIMARY KEY, ADD PRIMARY KEY (`GraphId`, `Id`,
                `StorageId`)
                """,
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
                VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
                (UNHEX('11111111111111111111111111111111'), 7, 'second', 1, 'ok')
                """,
                cancellationToken);
        }
        else
        {
            foreach (var index in source
                .Metadata
                .GetIndexes()
                .Where(index => index.Properties[0] == graph))
            {
                var name = index.GetDatabaseName()
                    ?? throw new InvalidOperationException("The fixture index has no actual database name.");

                forged.Expected.Add(
                    name,
                    index
                        .Properties
                        .Select(property => property.GetColumnName(table.Store)!)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());

                var changed = index.Properties.Count == 1
                    ? locator.ToArray()
                    : index
                        .Properties
                        .Skip(1)
                        .Concat(index.Properties.Take(1))
                        .ToArray();

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    $$"""DROP INDEX {{helper.DelimitIdentifier(name)}} ON {{table.Address}}""",
                    cancellationToken);

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    $$"""
                    CREATE {{(index.IsUnique
                        ? "UNIQUE "
                        : string.Empty)}}INDEX {{helper.DelimitIdentifier(name)}} ON {{table.Address}}
                    ({{string.Join(", ", changed.Select(property => table.Column(property)))}})
                    """,
                    cancellationToken);
            }

            if (forged.Expected.Count == 0)
            {
                throw new InvalidOperationException("The fixture has no installed graph-prefix index to change.");
            }
        }

        var actual = await MaintenanceFixture.ScalarAsync(
            context,
            primary
                ? "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7"
                : """
                SELECT COUNT(*)
                FROM information_schema.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'MaintNodes' AND SEQ_IN_INDEX = 1 AND
                COLUMN_NAME = 'GraphId'
                """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        forged.Armed = true;
        var visited = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (!primary)
            {
                _ = await MySqlGraphNativeIndexQualification.QualifyIndexAsync(
                    frame,
                    table,
                    [graph],
                    cancellationToken);

                return;
            }

            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                source.Metadata,
                new Dictionary<IProperty, object?> { [graph] = 7L },
                cancellationToken);

            using var cursor = range.OpenCursor(locator);

            while (true)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    break;
                }

                visited += page.Count;
            }
        });

        forged.Armed = false;
        await frame.CompensateAsync(
            failure ?? new IOException("The old native qualification was falsely admitted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            primary
                ? 2L
                : 0L,
            actual);

        Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(0, visited);

        if (!primary)
        {
            Assert.True(forged.Applied);
            Assert.True(forged.Reader?.InnerDisposed);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
