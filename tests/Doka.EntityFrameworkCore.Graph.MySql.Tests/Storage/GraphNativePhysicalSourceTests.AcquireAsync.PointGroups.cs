namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Returns each real row once while native aliases can match multiple candidate groups.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointGroups_ReturnCompleteRealRowsOnceWithNativeMatchMembership(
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

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var code = Property(metadata, nameof(PhysicalRow.Code));
        MySqlGraphPhysicalSource.PointGroup[] groups =
        [
            new(Point("alpha", 1, 1), Point("ALPHA", 1, 2)),
            new(Point("ALPHA", 1, 1)),
            new(Point("alpha", 2, 3)),
            new(Point("other", 4, 4)),
        ];

        List<NativeCode> actual = [];
        List<bool[]> matches = [];
        NativeCommandObservation[] commands;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (database.Probe.Observe())
        {
            using var page = await range.ReadGroupsAsync([code], groups, cancellationToken);

            if (page is not null)
            {
                for (var row = 0; row < page.Count; row++)
                {
                    actual.Add((NativeCode)page.Value(row, code)!);
                    matches.Add(
                        Enumerable
                            .Range(0, groups.Length)
                            .Select(group => page.Matches(row, group))

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray());
                }
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { new NativeCode("one"), new NativeCode("two"), new NativeCode("three") }, actual);
        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, matches[0]);
        Assert.Equal(s_expectedBoolTrueFalseFalseFalse, matches[1]);
        Assert.Equal(s_expectedBoolFalseFalseTrueFalse, matches[2]);
        var point = Assert.Single(
            commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.DoesNotContain("LIMIT", point.Sql, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", point.Sql, StringComparison.Ordinal);
        Assert.Equal(21, point.Parameters.Count);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Preserves the actual unsigned 64th bit without duplicating forward/reverse aliases.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointGroups_PreserveAll64NativeMaskBitsAndReuseParameterSlots(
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

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 512 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var groups = Enumerable
            .Range(0, 64)
            .Select(_ => new MySqlGraphPhysicalSource.PointGroup(
                Point("alpha", 1, 1),
                Point("ALPHA", 1, 1)))
            .ToArray();

        int count;
        bool[] matches = [];
        NativeCommandObservation[] commands;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (database.Probe.Observe())
        {
            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                groups,
                cancellationToken);

            count = page?.Count ?? 0;

            if (page is not null)
            {
                matches = Enumerable
                    .Range(0, 64)
                    .Select(group => page.Matches(0, group))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(64, matches.Length);
        Assert.All(matches, Assert.True);
        var point = Assert.Single(
            commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Equal(513, point.Parameters.Count);
        Assert.DoesNotContain("LIMIT", point.Sql, StringComparison.Ordinal);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Observes genuine empty point EOF without allocating a result page or fictitious row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_EmptyPointGroups_NeedOnlyHeldRangeAndInputTupleReservations(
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

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        bool empty;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 99, 99))],
                cancellationToken);

            empty = page is null;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(empty);
        Assert.Equal(3L, execution.PeakRetainedRecords);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Snapshots all caller point coordinates before the first native qualification await.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointInputs_RemainIndependentWhenCallerMutatesDuringNativeQualification(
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

        await SeedAsync(database, cancellationToken);
        var values = Point("alpha", 1, 1);
        var callback = new PointCallerMutation(values);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        int count;
        bool matched;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            callback.Armed = true;
            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                [new MySqlGraphPhysicalSource.PointGroup(values)],
                cancellationToken);

            count = page?.Count ?? 0;
            matched = page?.Matches(0, 0) is true;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.Equal("other", values[0]);
        Assert.Equal(new byte[] { 255 }, (byte[])values[2]!);
        Assert.Equal(1, count);
        Assert.True(matched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Requires genuine native point values and the original EF owner even under Host callbacks.</summary>
    [Theory]
    [MemberData(nameof(PointReaderCases))]
    public async Task AcquireAsync_PointGroupReaderOriginAndCleanup_RemainAuthoritative(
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
        var primary = new InvalidOperationException("actual point reader callback failure");
        var callback = new PointReadFault(mode, primary);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        NativeCode? actual = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
                cancellationToken);

            var code = Property(metadata, nameof(PhysicalRow.Code));
            using var page = await range.ReadGroupsAsync(
                [code],
                [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1))],
                cancellationToken);

            actual = page is null
                ? null
                : (NativeCode)page.Value(0, code)!;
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
        }
    }
}
