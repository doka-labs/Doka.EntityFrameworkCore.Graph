namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Uses native lock-wait errors to prove the complete acquired range before reading a page.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_FullRange_DrainProtectsInsertGapsBeforeAnyBoundedPage(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var requested = empty
            ? "missing"
            : "ALPHA";

        await using var competing = new MySqlConnection(context.Database.GetConnectionString());
        await competing.OpenAsync(cancellationToken);
        await ExecuteAsync(competing, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        await using var competingTransaction = await competing.BeginTransactionAsync(cancellationToken);

        // Act
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = requested },
            cancellationToken);

        await using var insert = competing.CreateCommand();
        insert.Transaction = competingTransaction;
        insert.CommandText = """
        INSERT INTO `PhysicalRows` (`Scope`, `Ordinal`, `Token`, `Id`, `Code`, `Kind`)
        VALUES (@scope, 9, X'09', '00000000-0000-0000-0000-000000000009', 'waiting', 'D')
        """;

        insert.Parameters.AddWithValue("@scope", requested);
        var failure = await Record.ExceptionAsync(async () => await insert.ExecuteNonQueryAsync(cancellationToken));
        using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
        using var page = await cursor.ReadAsync(1, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(
            empty
                ? 0
                : 1,
            page?.Count ?? 0);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Ignores wrapper values, rejects fabricated dispatch and preserves actual disposal failures.</summary>
    [Theory]
    [MemberData(nameof(ReaderCases))]
    public async Task AcquireAsync_NativeReaderOriginAndCleanup_AreRequiredAtEachBoundary(
        string target,
        string mode,
        bool pageBoundary,
        bool payloadOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var primary = new InvalidOperationException("actual physical callback failure");
        var callback = new ReaderFault(mode, pageBoundary, primary, payloadOnly: payloadOnly);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var code = Property(metadata, nameof(PhysicalRow.Code));
        NativeCode? actual = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
                cancellationToken);

            using var cursor = range.OpenCursor([code]);
            using var page = await cursor.ReadAsync(1, cancellationToken);
            actual = Assert.IsType<NativeCode>(
                (page ?? throw new InvalidOperationException("No native row.")).Value(0, code));
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        AssertCallbackCounts(callback, mode, pageBoundary, payloadOnly);

        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);

        if (mode == "wrap")
        {
            Assert.Null(failure);
            Assert.Equal(new NativeCode("one"), actual);
            Assert.True(callback.WrapperDisposed);
        }
        else if (mode is "throw" or "dispose")
        {
            Assert.Same(primary, failure);
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(actual);
            Assert.Equal(pageBoundary, boundary.HasQualifiedRollbackMarker);
        }
    }

    private static void AssertCallbackCounts(
        ReaderFault callback,
        string mode,
        bool pageBoundary,
        bool payloadOnly
    )
    {
        Assert.Equal(
            pageBoundary && !payloadOnly && mode is "wrap"
                ? 2
                : 1,
            callback.Calls);

        Assert.Equal(
            pageBoundary && !payloadOnly
                ? 1
                : 0,
            callback.MaximumCalls);

        Assert.Equal(
            pageBoundary && (payloadOnly || mode is "wrap")
                ? 1
                : 0,
            callback.PayloadCalls);

        Assert.Equal(
            pageBoundary
                ? 0
                : 1,
            callback.RangeCalls);
    }

    /// <summary>Rejects actual final native parameter redirection before an empty prefix can gain authority.</summary>
    [Theory]
    [MemberData(nameof(RedirectCases))]
    public async Task AcquireAsync_Redirected_EmptyPrefixCannotPublishARangeOrPage(
        string target,
        string stage,
        bool pageBoundary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new ParameterRedirect(stage, pageBoundary);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "missing" },
                cancellationToken);

            if (pageBoundary)
            {
                using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
                using var page = await cursor.ReadAsync(1, cancellationToken);
            }

            published = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.Equal("missing", callback.Before);
        Assert.Equal("Alpha", callback.After);
        Assert.NotNull(failure);
        Assert.False(published);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(pageBoundary, boundary.HasQualifiedRollbackMarker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves genuine cancellation and shared execution limits with every owner released.</summary>
    [Theory]
    [MemberData(nameof(BudgetCases))]
    public async Task AcquireAsync_FailedPage_KeepsExecutionOriginAndBalancesRetainedOwnership(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var clock = new ManualClock();
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var limits = new GraphQueryOptions
        {
            MaxRetainedSearchStates = mode == "retained"
                ? 3
                : 64,
            MaxExaminedTransitions = mode == "examined"
                ? 1000
                : null,
            MaxElapsedTime = mode == "elapsed"
                ? TimeSpan.FromSeconds(1)
                : null,
        };

        var execution = new GraphExecutionScope(
            limits,
            clock,
            observations: null,
            cancellationToken: cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>
            {
                [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha",
            },
            cancellationToken))
        using (var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]))
        {
            if (mode == "cancel")
            {
                await demand.CancelAsync();
            }
            else if (mode == "elapsed")
            {
                clock.Advance();
            }

            if (mode == "examined")
            {
                while (execution.RemainingTransitions is > 0)
                {
                    execution.AcquireTransition();
                }
            }

            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await cursor.ReadAsync(2, demand.Token);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The bounded page succeeded."),
            cancellationToken);

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);

        if (mode == "cancel")
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(failure);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
        }
    }

    /// <summary>Proves genuine empty EOF with capacity for only the range and cursor.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_EmptyPage_NeedsNoFictitiousRowOrPageReservation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        bool empty;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "empty" },
            cancellationToken))
        using (var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]))
        {
            using var page = await cursor.ReadAsync(1, cancellationToken);
            empty = page is null;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(empty);
        Assert.Equal(2L, execution.PeakRetainedRecords);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
    }
}
