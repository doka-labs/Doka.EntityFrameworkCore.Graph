namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInstalledStageDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Qualifies real installed fields before one genuine claim and deletes only that operation.</summary>
    [Theory]
    [MemberData(nameof(SourceProfiles))]
    public async Task CreateInstalledAsync_InstalledStage_UsesActualMappedDomainsAndOneRealOperationClaim(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, profile),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, GraphType(profile));
        var layout = Layout(binding);
        var storage = binding.Descriptor.Workset.InstalledObserved(layout);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var operationId = Guid.NewGuid();
        var pending = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
            frame,
            binding,
            storage,
            operationId,
            cancellationToken);

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;

        if (profile is "timestamp")
        {
            await DescribeProducerFactsAsync(context, storage, cancellationToken);
        }

        using var observed = database.Probe.Observe();

        // Act
        try
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                frame,
                binding,
                layout,
                source,
                pending,
                cancellationToken);

            domains.RequireCurrent(frame, binding, domains.Table, layout);
            Assert.Same(pending, domains.Table.RequireInstalled(frame, binding));
            Assert.Equal(
                1L,
                await CountAsync(context, storage.Owner, storage.OwnerOperationId, operationId, cancellationToken));

            Assert.Equal(
                0L,
                await CountAsync(context, storage.Rows, storage.RowOperationId, operationId, cancellationToken));

            var layoutFields = layout.Fields;

            // WHY: Verify installed native domains in the declared staged field order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < layoutFields.Count; fieldIndex++)
            {
                var field = layoutFields[fieldIndex];
                var actual = domains.RequireField(frame, binding, domains.Table, layout, field.Origin, field.Carrier);
                var original = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
                Assert.NotSame(original, actual);
                Assert.True(MySqlGraphNativeColumnFacts.SameRepresentation(original, actual));
                Assert.Equal(original.Nullable, actual.Nullable);
                Assert.Equal(original.Length, actual.Length);
                Assert.Equal(original.Precision, actual.Precision);
                Assert.Equal(original.Scale, actual.Scale);
                if (original.NativeFiniteMemberHex is not null)
                {
                    Assert.Equal(original.NativeFiniteMemberHex, actual.NativeFiniteMemberHex);
                    Assert.NotSame(original.NativeFiniteMemberHex, actual.NativeFiniteMemberHex);
                }
            }
        }
        finally
        {
            await pending.DisposeAsync();
            domains?.Dispose();
        }

        var remaining = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, remaining);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("ALTER ", StringComparison.Ordinal));

        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith("CREATE ", StringComparison.Ordinal))
            .ToArray();

        if (profile is "enum"
            && !database.Target.IsMariaDb)
        {
            // WHY: The installed stage is already migrated. Only MySQL's finite-member observer
            // creates an inherited CTAS scratch table, rather than using MariaDB TYPE OF grammar.
            var finite = Assert.Single(creates);
            Assert.StartsWith("CREATE TEMPORARY TABLE ", finite.Sql, StringComparison.Ordinal);

            // WHY: Match the producer's single-line CTAS fragment; wrapping stays inside the C# interpolation.
            Assert.Contains(
                $$"""
                 AS SELECT CAST(0 AS UNSIGNED) AS `n`, `P0` AS `v` FROM {{
                     Address(context, storage.Rows)
                 }} LIMIT 0
                """,
                finite.Sql,
                StringComparison.Ordinal);

            Assert.Single(
                database.Probe.Commands,
                command => command.Sql.StartsWith("SHOW FULL COLUMNS FROM ", StringComparison.Ordinal));
        }
        else
        {
            Assert.Empty(creates);
        }

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                $$"""INSERT INTO {{Address(context, storage.Owner)}} """,
                StringComparison.Ordinal));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects actual domain, producer, index and owner-FK drift before any claim is dispatched.</summary>
    [Theory]
    [MemberData(nameof(Drifts))]
    public async Task CreateInstalledAsync_InstalledStageSchemaDrift_NeverAcquiresOperationOwnership(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InstalledStageGraph<string>));
        var layout = Layout(binding);
        var storage = binding.Descriptor.Workset.InstalledObserved(layout);
        var sql = context.GetService<ISqlGenerationHelper>();
        var rowStore = StoreObjectIdentifier.Table(storage.Rows.GetTableName()!, storage.Rows.GetSchema());
        var ownerStore = StoreObjectIdentifier.Table(storage.Owner.GetTableName()!, storage.Owner.GetSchema());
        var valueIndex = layout
            .Fields
            .ToList()
            .FindIndex(field => field.Origin.Name == "Value");

        Assert.True(valueIndex >= 0);
        var value = sql.DelimitIdentifier(
            storage
                .StoredFields[valueIndex]
                .GetColumnName(rowStore)!);

        var rowOperation = sql.DelimitIdentifier(storage.RowOperationId.GetColumnName(rowStore)!);
        var ownerOperation = sql.DelimitIdentifier(storage.OwnerOperationId.GetColumnName(ownerStore)!);
        var sequence = sql.DelimitIdentifier(storage.RowSequence.GetColumnName(rowStore)!);
        var source = sql.DelimitIdentifier(
            storage
                .StoredFields[layout.PrimaryKey[0]]
                .GetColumnName(rowStore)!);

        var canonical = sql.DelimitIdentifier(storage.CanonicalIndex!.GetDatabaseName()!);
        var foreign = sql.DelimitIdentifier(
            storage
                .Rows
                .GetForeignKeys()
                .Single()
                .GetConstraintName(rowStore, ownerStore)!);

        var command = drift switch
        {
            "length" => $$"""MODIFY COLUMN {{value}} VARCHAR(31) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL""",
            "collation" => $$"""
                MODIFY COLUMN {{value}} VARCHAR(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci NOT NULL
                """,
            "nullable" => $$"""MODIFY COLUMN {{value}} VARCHAR(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL""",
            "default" => $$"""ALTER COLUMN {{value}} SET DEFAULT 'unrelated business default'""",
            "computed" => $$"""MODIFY COLUMN {{value}} VARCHAR(32) GENERATED ALWAYS AS ('computed') STORED""",
            "auto" => $$"""
                MODIFY COLUMN {{sequence}} BIGINT NOT NULL AUTO_INCREMENT, ADD KEY `AutoControl` ({{sequence}})
                """,
            "primary" => $$"""DROP PRIMARY KEY, ADD PRIMARY KEY ({{rowOperation}},{{sequence}},{{source}})""",
            "drop-index" => $$"""DROP INDEX {{canonical}}""",
            "prefix-index" => $$"""DROP INDEX {{canonical}}, ADD INDEX {{canonical}} ({{value}}(4))""",
            "unique-index" => $$"""DROP INDEX {{canonical}}, ADD UNIQUE INDEX {{canonical}} ({{value}})""",
            "ignored-index" => $$"""
                ALTER INDEX {{canonical}}{{(database.Target.IsMariaDb ? " IGNORED" : " INVISIBLE")}}
                """,
            "drop-fk" => $$"""DROP FOREIGN KEY {{foreign}}""",
            "fk-rule" => $$"""
                ADD CONSTRAINT {{foreign}} FOREIGN KEY ({{rowOperation}}) REFERENCES
                {{Address(context, storage.Owner)}} ({{ownerOperation}}) ON DELETE RESTRICT
                """,
            _ => throw new InvalidOperationException("The actual native drift case is not declared."),
        };

        if (drift is "fk-rule")
        {
            // WHY: Older MariaDB retains the FK name until the DROP statement completes.
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{Address(context, storage.Rows)}} DROP FOREIGN KEY {{foreign}}""",
                cancellationToken);
        }

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""ALTER TABLE {{Address(context, storage.Rows)}} {{command}}""",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var operationId = Guid.NewGuid();
        var pending = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
            frame,
            binding,
            storage,
            operationId,
            cancellationToken);

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                frame,
                binding,
                layout,
                columns,
                pending,
                cancellationToken);
        });

        await pending.DisposeAsync();
        domains?.Dispose();

        // WHY: Release columns and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Actual schema drift qualified."),
            cancellationToken);

        var ownerRows = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        // Assert
        Assert.Null(domains);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(
            database.Probe.Commands,
            item => item.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));

        Assert.Equal(0L, ownerRows);

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
