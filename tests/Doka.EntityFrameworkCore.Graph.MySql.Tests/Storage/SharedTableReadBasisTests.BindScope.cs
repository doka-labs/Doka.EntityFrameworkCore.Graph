namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Qualifies implicit presence facets before any dependent row is returned.</summary>
    [Theory]
    [MemberData(nameof(DriftCases))]
    public async Task BindScope_ActualPrimaryAndImplicitPresenceDrift_RejectBeforeDependentUse(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var sql = drift switch
        {
            "primary" => "ALTER TABLE `SharedRows` DROP PRIMARY KEY, ADD PRIMARY KEY (`Storage`,`Partition`,`Id`)",
            "primary-prefix" => "ALTER TABLE `SharedRows` DROP PRIMARY KEY, ADD PRIMARY KEY (`Partition`(4),`Storage`)",
            "presence-width" => "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` bigint NULL",
            "presence-sign" => "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` int unsigned NULL",
            "presence-null" => "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` int NOT NULL",
            "text-collation" => """
                ALTER TABLE `SharedRows` MODIFY `Partition` varchar(16) CHARACTER SET utf8mb4 COLLATE
                utf8mb4_bin NOT NULL
                """,
            _ => "ALTER TABLE `SharedRows` CHANGE `PresenceMarker` `UnmappedPresence` int NULL",
        };

        if (drift is "presence-null")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `SharedRows` SET `PresenceMarker`=0 WHERE `PresenceMarker` IS NULL",
                cancellationToken);
        }

        if (drift is "text-collation")
        {
            // WHY: Generated adjacency FKs otherwise reject fixture DDL before Graph observes the drift.
            // Drop only actual references to the altered column; retain every unrelated constraint.
            await DropPartitionReferencesAsync(context, cancellationToken);
        }

        await MaintenanceFixture.ExecuteAsync(context, sql, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var consumed = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var current = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share);

            using var rows = await current.ReadAsync(execution, 1, cancellationToken);
            consumed += rows?.Count ?? 0;
        });

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Native drift was not rejected."),
            CancellationToken.None);

        // Assert
        // WHY: The diagnostic argument is evaluated even when a null result makes the type assertion fail.
        // ReSharper disable once ConstantConditionalAccessQualifier
        Assert.True(failure is GraphQueryException, failure?.ToString());
        Assert.IsType<GraphQueryException>(failure);

        if (drift is "presence-missing")
        {
            var query = Assert.IsType<GraphQueryException>(failure);
            var native = Assert.IsType<MySqlException>(query.InnerException);
            Assert.Equal(MySqlErrorCode.BadFieldError, native.ErrorCode);
            Assert.Equal(1054, native.Number);
        }

        Assert.Equal(0, consumed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Unrelated failures in the same physical source dispatch retain their native contract.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task BindScope_NativeSourceLockFailures_KeepTheOriginalDriverException(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, false, cancellationToken);
        await using var writer = database.CreateContext();
        await using var held = await writer.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            writer,
            "UPDATE `SharedRows` SET `Cost`=1 WHERE `Partition`='ALPHA' AND `Storage`=101",
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(context, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var consumed = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var current = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share);

            using var rows = await current.ReadAsync(execution, 1, cancellationToken);
            consumed += rows?.Count ?? 0;
        });

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native source lock failure was not observed."),
            CancellationToken.None);

        await held.RollbackAsync(cancellationToken);

        // Assert
        var native = Assert.IsType<MySqlException>(failure);
        Assert.Equal(MySqlErrorCode.LockWaitTimeout, native.ErrorCode);
        Assert.Equal(1205, native.Number);
        Assert.Equal(0, consumed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Actual runtime context values remain part of the exact EF root used by current source reads.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task BindScope_RuntimeNamed_FiltersPreserveTheExecutingContextValue(
        string target,
        bool otherGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, true, cancellationToken);
        var options = new DbContextOptionsBuilder<FilteredContext>();
        database.ConfigureOptions(options, false, true);
        await using var context = new FilteredContext(options.Options)
        {
            CurrentGraph = otherGraph
                ? 8L
                : 7L,
        };

        database.TrackContext(context);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var expected = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7 && row.Enabled)
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        List<long> actual = [];

        // Act
        using (var current = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(7L),
            MySqlGraphWriterLock.Share))
        {
            using var rows = await current.ReadAsync(execution, 8, cancellationToken);

            if (rows is not null)
            {
                actual.AddRange(
                    rows.Rows.Select(row => (long)current.Value(
                        row,
                        source.Metadata.FindProperty(nameof(Detail.Id))!)!));
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            otherGraph
                ? []
                : new long[] { 11, 12, 13 },
            expected);

        Assert.Equal(expected, actual.Order());
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
