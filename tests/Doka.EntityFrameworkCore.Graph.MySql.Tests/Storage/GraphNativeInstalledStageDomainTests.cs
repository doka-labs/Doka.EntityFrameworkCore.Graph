namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires actual migrated domains and original claim/cleanup receipts for installed stages.</summary>
public sealed class GraphNativeInstalledStageDomainTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeInstalledStageDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Includes each native value family with a distinct copied-domain or default path.</summary>
    public static TheoryData<string, string> SourceProfiles => Cases(["varchar", "enum", "binary", "timestamp"]);

    /// <summary>Corrupts actual owned schema before the host transaction, without disabling native checks.</summary>
    public static TheoryData<string, string> Drifts => Cases(
    [
        "length", "collation", "nullable", "default", "computed", "auto", "primary", "drop-index",
        "prefix-index", "unique-index", "ignored-index", "drop-fk", "fk-rule",
    ]);

    /// <summary>Uses the actual native ownership and cleanup producers under adversarial callbacks.</summary>
    public static TheoryData<string, string> Schedules => Cases(
        ["forge-result", "suppress-claim", "throw-claim", "mutate-input", "suppress-owner-delete", "primary-cleanup"]);

    private static TheoryData<string, string> Cases(
        string[] modes
    )
    {
        var cases = new TheoryData<string, string>();
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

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
                await CountAsync(
                    context,
                    storage.Owner,
                    storage.OwnerOperationId,
                    operationId,
                    cancellationToken));

            Assert.Equal(
                0L,
                await CountAsync(
                    context,
                    storage.Rows,
                    storage.RowOperationId,
                    operationId,
                    cancellationToken));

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

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, remaining);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "ALTER ",
                StringComparison.Ordinal));

        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                "CREATE ",
                StringComparison.Ordinal))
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
                command => command.Sql.StartsWith(
                    "SHOW FULL COLUMNS FROM ",
                    StringComparison.Ordinal));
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

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Actual schema drift qualified."),
            cancellationToken);

        // Assert
        Assert.Null(domains);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(
            database.Probe.Commands,
            item => item.Sql.StartsWith(
                "INSERT INTO ",
                StringComparison.Ordinal));

        Assert.Equal(
            0L,
            await CountAsync(
                context,
                storage.Owner,
                storage.OwnerOperationId,
                operationId,
                cancellationToken));

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A real duplicate never grants ownership or deletes the preexisting operation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateInstalledAsync_InstalledOperationCollision_PreservesTheOtherActualOwner(
        string target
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
        var operationId = Guid.NewGuid();
        await SeedOwnerAsync(context, storage, operationId, cancellationToken);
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

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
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
                source,
                pending,
                cancellationToken);
        });

        var cleanup = await Record.ExceptionAsync(async () => await pending.DisposeAsync());
        var remaining = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The duplicate acquired ownership."),
            cancellationToken);

        // Assert
        Assert.Null(domains);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Contains(
            Flatten(cleanup),
            error => error is GraphQueryException
            {
                Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
            });

        Assert.Equal(1L, remaining);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "DELETE FROM ",
                StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains genuine completion despite result forgery and never clears uncertain ownership.</summary>
    [Theory]
    [MemberData(nameof(Schedules))]
    public async Task CreateInstalledAsync_InstalledClaimAndCleanup_FollowOriginalNativeReceipts(
        string target,
        string mode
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

        var primary = new InvalidOperationException("The controlled owner completion callback failed.");
        var secondary = new InvalidOperationException("The controlled installed row cleanup failed.");
        var fault = new OwnershipFault(mode, primary, secondary);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InstalledStageGraph<string>));
        var layout = Layout(binding);
        var storage = binding.Descriptor.Workset.InstalledObserved(layout);
        fault.Owner = Address(context, storage.Owner);
        fault.Rows = Address(context, storage.Rows);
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
        fault.Armed = true;
        using var observed = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                frame,
                binding,
                layout,
                source,
                pending,
                cancellationToken);
        });

        var beforeCleanup = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        var cleanup = await Record.ExceptionAsync(async () => await pending.DisposeAsync());
        var afterCleanup = await CountAsync(
            context,
            storage.Owner,
            storage.OwnerOperationId,
            operationId,
            cancellationToken);

        domains?.Dispose();

        // WHY: Release source and range before the following parent proof/frame finalization (fault.Armed = false;);
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        fault.Armed = false;
        if (failure is not null
            || cleanup is not null)
        {
            await frame.CompensateAsync(failure ?? cleanup!, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // Assert
        Assert.True(fault.Entered);
        if (mode is "forge-result" or "suppress-owner-delete")
        {
            Assert.Null(failure);
            Assert.NotNull(domains);
            Assert.Equal(1L, beforeCleanup);
        }
        else if (mode is "throw-claim" or "primary-cleanup")
        {
            Assert.Same(primary, failure);
            Assert.Null(domains);
            Assert.Equal(1L, beforeCleanup);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(domains);
            Assert.Equal(0L, beforeCleanup);
        }

        if (mode is "suppress-claim" or "mutate-input")
        {
            Assert.Contains(
                Flatten(cleanup),
                error => error is GraphQueryException
                {
                    Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
                });

            Assert.Equal(0L, afterCleanup);
        }
        else if (mode is "suppress-owner-delete")
        {
            Assert.NotNull(cleanup);
            Assert.Equal(1L, afterCleanup);
        }
        else if (mode is "primary-cleanup")
        {
            Assert.Contains(Flatten(cleanup), error => ReferenceEquals(error, secondary));
            Assert.Equal(0L, afterCleanup);
        }
        else
        {
            Assert.Null(cleanup);
            Assert.Equal(0L, afterCleanup);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static async Task DescribeProducerFactsAsync(
        NativeContext context,
        GraphInstalledObservedLayout storage,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT TABLE_NAME,COLUMN_NAME,COLUMN_DEFAULT,EXTRA,EXTRA IS NULL,HEX(EXTRA),GENERATION_EXPRESSION,
        GENERATION_EXPRESSION IS NULL FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME IN (@rows,@owner) ORDER BY TABLE_NAME,ORDINAL_POSITION
        """;

        foreach (var pair in new[]
            {
                (Name: "@rows", Value: storage.Rows.GetTableName()),
                (Name: "@owner", Value: storage.Owner.GetTableName()),
            })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = pair.Name;
            parameter.DbType = DbType.String;
            parameter.Value = pair.Value;
            command.Parameters.Add(parameter);
        }

        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));

        while (await native.ReadAsync(cancellationToken))
        {
            TestContext.Current.TestOutputHelper?.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        table = native.GetString(0),
                        column = native.GetString(1),
                        nativeDefault = MySqlTestSessionFacts.DescribeCell(native, 2),
                        extra = MySqlTestSessionFacts.DescribeCell(native, 3),
                        extraIsSqlNull = native.GetBoolean(4),
                        extraHex = native.IsDBNull(5)
                            ? null
                            : native.GetString(5),
                        generation = MySqlTestSessionFacts.DescribeCell(native, 6),
                        generationIsSqlNull = native.GetBoolean(7),
                    }));
        }
    }

    private static ReadOnlyCollection<Exception> Flatten(
        Exception? failure
    ) => failure switch
    {
        null => [],
        AggregateException aggregate => aggregate.Flatten()
            .InnerExceptions,
        _ => [failure],
    };

    private static async Task SeedOwnerAsync(
        NativeContext context,
        GraphInstalledObservedLayout storage,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        var store = StoreObjectIdentifier.Table(storage.Owner.GetTableName()!, storage.Owner.GetSchema());
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            INSERT INTO {{Address(context, storage.Owner)}} ({{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(
                        storage.OwnerOperationId.GetColumnName(store)!)
            }}) VALUES (@op)
            """;

        command.Parameters.Add(
            storage
                .OwnerOperationId
                .GetRelationalTypeMapping()
                .CreateParameter(command, "@op", operationId));

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static GraphObservedRelationLayout Layout(
        GraphBinding binding
    )
    {
        var dependent = binding.Descriptor.Sources.Single(source => source.SourceKey is not null);

        return GraphWorksetDescriptor.ObservedLayout(binding.Descriptor, dependent, dependent.SourceKey!);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphObservedRelationLayout layout,
        MySqlGraphPhysicalSource.Range range,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
            frame,
            observation,
            binding,
            layout.Source,
            range.RequireLocator(frame, layout.Source.Metadata),
            layout
                .Fields
                .Select(field => field.Origin)
                .ToArray(),
            cancellationToken);
    }

    private static string Address(
        NativeContext context,
        IEntityType metadata
    ) => context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(metadata.GetTableName()!, metadata.GetSchema());

    private static async Task<long> CountAsync(
        NativeContext context,
        IEntityType metadata,
        IProperty operation,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        var store = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $$"""
            SELECT COUNT(*) FROM {{Address(context, metadata)}} WHERE {{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(operation.GetColumnName(store)!)
            }}=@op
            """;

        command.Parameters.Add(
            operation
                .GetRelationalTypeMapping()
                .CreateParameter(command, "@op", operationId));

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static Type GraphType(
        string profile
    ) => profile switch
    {
        "binary" => typeof(InstalledStageGraph<byte[]>),
        "timestamp" => typeof(InstalledStageGraph<DateTime>),
        _ => typeof(InstalledStageGraph<string>),
    };

    private static void Configure(
        ModelBuilder model,
        string profile
    )
    {
        if (profile is "binary")
        {
            Configure<byte[]>(model, "varbinary(16)");
        }
        else if (profile is "timestamp")
        {
            Configure<DateTime>(model, "timestamp(6)");
        }
        else
        {
            Configure<string>(
                model,
                profile is "enum"
                    ? "enum('a','\u00e9','z')"
                    : "varchar(32)");
        }
    }

    private static void Configure<TKey>(
        ModelBuilder model,
        string columnType
    )
        where TKey : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        model
            .Entity<InstalledNode<TKey>>()
            .ToTable("InstalledStageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InstalledNode<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InstalledNode<TKey>>()
            .Property(row => row.Value)
            .HasColumnType(columnType)
            .IsRequired();

        model
            .Entity<InstalledEdge<TKey>>()
            .ToTable("InstalledStageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InstalledEdge<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InstalledEdge<TKey>>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<InstalledEdge<TKey>>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<InstalledStageGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("stage.installed.domains")
                .IsDirected()
                .FixedInstance(7L)
                .UseInstalledWorksets("ObservedStage");

            graph.HostNodes<InstalledNode<TKey>>(source => source.HasNodeKey(row => row.Value));
            graph.Edges<InstalledEdge<TKey>>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    /// <summary>Declares an actual installed principal purpose with its original canonical value type.</summary>
    public sealed class InstalledStageGraph<TKey> : GraphAccess<long, TKey>
        where TKey : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InstalledNode<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public required TKey Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InstalledEdge<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public required InstalledNode<TKey> From { get; set; }
        public required InstalledNode<TKey> To { get; set; }
    }

    private sealed class OwnershipFault : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly Exception _primary;
        private readonly Exception _secondary;

        public OwnershipFault(
            string mode,
            Exception primary,
            Exception secondary
        )
        {
            _mode = mode;
            _primary = primary;
            _secondary = secondary;
        }

        internal bool Armed { get; set; }
        internal bool Entered { get; private set; }
        internal string Owner { get; set; } = string.Empty;
        internal string Rows { get; set; } = string.Empty;

        private bool Claim(
            DbCommand command
        ) => Armed
            && command.CommandText.StartsWith($$"""INSERT INTO {{Owner}} """, StringComparison.Ordinal);

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Claim(result)
                && _mode is "mutate-input")
            {
                Entered = true;
                Assert.Single(result.Parameters.Cast<DbParameter>())
                    .Value = Guid.NewGuid();
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Claim(command)
                && _mode is "suppress-claim")
            {
                Entered = true;
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            if (Armed
                && _mode is "primary-cleanup"
                && command.CommandText.StartsWith(
                    $$"""DELETE FROM {{Rows}} """,
                    StringComparison.Ordinal))
            {
                throw _secondary;
            }

            if (Armed
                && _mode is "suppress-owner-delete"
                && command.CommandText.StartsWith($$"""DELETE FROM {{Owner}} """, StringComparison.Ordinal))
            {
                Entered = true;
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Claim(command))
            {
                return ValueTask.FromResult(result);
            }

            Entered = true;
            if (_mode is "throw-claim" or "primary-cleanup")
            {
                throw _primary;
            }

            return ValueTask.FromResult(
                _mode is "forge-result"
                    ? 37
                    : result);
        }
    }
}
