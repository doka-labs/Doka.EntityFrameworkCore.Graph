namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Only the complete actual private schema can qualify an already acquired native range.</summary>
    [Theory]
    [MemberData(nameof(InstalledShapes))]
    public async Task RequireAsync_PrivateQualifier_ComparesActualColumnsProducersConstraintsAndNativeFacets(
        string target,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureStorageModel(model, shape is "collation"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(StorageGraph));
        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = StoreObjectIdentifier.Table(
            binding.Source.Metadata.GetTableName()!,
            binding.Source.Metadata.GetSchema());

        var address = helper.DelimitIdentifier(table.Name, table.Schema);
        var version = binding.Components.Single(property => property.Name == "PrivateVersion");
        var versionColumn = helper.DelimitIdentifier(version.GetColumnName(table)!);
        var mapping = version.GetRelationalTypeMapping();
        var constant = mapping.GenerateSqlLiteral(Guid.Empty);

        if (shape is "default")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} ALTER COLUMN {{versionColumn}} SET DEFAULT {{constant}}""",
                cancellationToken);
        }
        else if (shape is "generated")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{address}} MODIFY {{versionColumn}} {{mapping.StoreType}} GENERATED ALWAYS AS
                ({{constant}}) STORED
                """,
                cancellationToken);
        }
        else if (shape is "nullable")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} MODIFY {{versionColumn}} {{mapping.StoreType}} NULL""",
                cancellationToken);
        }
        else if (shape is "collation")
        {
            var coordinate = binding.Address.Single(property => property.ClrType == typeof(string));
            var coordinateMapping = coordinate.GetRelationalTypeMapping();
            var coordinateColumn = helper.DelimitIdentifier(coordinate.GetColumnName(table)!);
            Assert.Equal("OwnerAddress0", coordinate.Name);
            Assert.Empty(binding.Source.Metadata.GetForeignKeys());
            Assert.Equal(
                "utf8mb4_unicode_ci",
                definition.Descriptor.NativeFacts!.Properties.Single(fact
                        => fact.EntityName == binding.Source.Metadata.Name && fact.PropertyName == coordinate.Name)
                    .Collation);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{address}} MODIFY {{coordinateColumn}} {{coordinateMapping.StoreType}}
                CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL
                """,
                cancellationToken);

            Assert.Equal(
                "utf8mb4_bin",
                await ScalarTextAsync(
                    context,
                    """
                    SELECT COLLATION_NAME
                    FROM information_schema.COLUMNS
                    WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='NativePrivateStorage' AND
                    COLUMN_NAME='OwnerAddress0'
                    """,
                    cancellationToken));
        }
        else if (shape is "extra-column")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} ADD `Unexpected` bigint NOT NULL DEFAULT 0""",
                cancellationToken);
        }
        else if (shape is "extra-check")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} ADD CONSTRAINT `UnexpectedCheck` CHECK (`OwnerAddress0` <> '')""",
                cancellationToken);
        }
        else if (shape is "foreign-action")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                CascadeDeleteRuleSql(binding, helper, table, address),
                cancellationToken);

            Assert.Equal(
                "CASCADE",
                await ScalarTextAsync(
                    context,
                    """
                    SELECT DELETE_RULE
                    FROM information_schema.REFERENTIAL_CONSTRAINTS
                    WHERE CONSTRAINT_SCHEMA=DATABASE() AND TABLE_NAME='NativePrivateStorage' AND
                    CONSTRAINT_NAME='ChangedPrivateDeleteRule'
                    """,
                    cancellationToken));
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(definition.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            facts,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var columns = await MySqlGraphPrivateProofStorage.RequireAsync(
                frame,
                definition,
                binding,
                range,
                cancellationToken);
        });

        if (failure is null
            && shape is "valid" or "default" or "extra-column")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // Assert
        if (shape is "valid" or "default" or "extra-column")
        {
            Assert.Null(failure);
        }
        else
        {
            var unsupported = Assert.IsType<GraphQueryException>(failure);
            Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, unsupported.Reason);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Transfers qualified domains and releases them when a subsequent schema check fails.</summary>
    [Theory]
    [MemberData(nameof(ColumnOwnershipCases))]
    public async Task RequireAsync_QualifiedColumnDomains_PreserveTransferAndFailureOwnership(
        string target,
        bool extraCheck
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureStorage,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (extraCheck)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                ALTER TABLE `NativePrivateStorage` ADD CONSTRAINT `UnexpectedColumnOwnerCheck` CHECK
                (`OwnerAddress0` <> '')
                """,
                cancellationToken);
        }

        var definition = GraphBinding.Create(context, typeof(StorageGraph));
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, definition.Descriptor.Sources.Single());
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100_000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            facts,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var observation = database.Probe.Observe();
        var before = execution.RetainedRecords
            ?? throw new InvalidOperationException("The actual retained-record budget is not active.");

        MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            columns = await MySqlGraphPrivateProofStorage.RequireAsync(
                frame,
                definition,
                binding,
                range,
                cancellationToken);
        });

        using var owned = columns;
        long? retainedWhileOwned = null;
        long? retainedAfterRelease = null;
        Exception? releasedAccess = null;

        if (!extraCheck
            && failure is null)
        {
            var actual = columns ?? throw new InvalidOperationException("The qualified native domains were lost.");
            actual.RequireCurrent(frame);
            retainedWhileOwned = execution.RetainedRecords;
            actual.Dispose();
            retainedAfterRelease = execution.RetainedRecords;

            // WHY: Record.Exception runs this check synchronously, before the await-using scope disposes frame.
            // ReSharper disable once AccessToDisposedClosure
            releasedAccess = Record.Exception(() => actual.RequireCurrent(frame));
            await frame.CompleteAsync(cancellationToken);
        }

        // Assert
        if (extraCheck)
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(columns);
            Assert.Equal(before, execution.RetainedRecords);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(before + 1L + range.Table.Properties.Length, retainedWhileOwned);
            Assert.Equal(before, retainedAfterRelease);
            Assert.IsType<ObjectDisposedException>(releasedAccess);
        }

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith("SELECT r.positionId, c.COLUMN_TYPE", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static string CascadeDeleteRuleSql(
        GraphPrivateProofSchema.Binding binding,
        ISqlGenerationHelper helper,
        StoreObjectIdentifier table,
        string address
    )
    {
        var foreign = binding
            .Source
            .Metadata
            .GetForeignKeys()
            .Single();

        var principal = StoreObjectIdentifier.Table(
            foreign.PrincipalEntityType.GetTableName()!,
            foreign.PrincipalEntityType.GetSchema());

        var name = helper.DelimitIdentifier(foreign.GetConstraintName(table, principal)!);
        var changedName = helper.DelimitIdentifier("ChangedPrivateDeleteRule");
        var dependent = string.Join(
            ',',
            foreign.Properties.Select(property => helper.DelimitIdentifier(property.GetColumnName(table)!)));

        var targetColumns = string.Join(
            ',',
            foreign.PrincipalKey.Properties.Select(property
                => helper.DelimitIdentifier(property.GetColumnName(principal)!)));

        return $$"""
            ALTER TABLE {{address}} DROP FOREIGN KEY {{name}}, ADD CONSTRAINT {{changedName}} FOREIGN
            KEY ({{dependent}}) REFERENCES
            {{helper.DelimitIdentifier(principal.Name, principal.Schema)}} ({{targetColumns}}) ON DELETE
            CASCADE
            """;
    }
}
