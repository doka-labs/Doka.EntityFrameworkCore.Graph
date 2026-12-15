namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Rejects actual in-place native point-parameter changes before returning match evidence.</summary>
    [Theory]
    [MemberData(nameof(PointParameterCases))]
    public async Task AcquireAsync_PointGroupParameterMutation_CannotPublishNativeMatches(
        string target,
        string stage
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
        var callback = new PointParameterMutation(stage);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var values = Point("alpha", 1, 1);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
                cancellationToken);

            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                [new MySqlGraphPhysicalSource.PointGroup(values)],
                cancellationToken);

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
        Assert.True(callback.NativeCommand);
        Assert.Same(callback.Before, callback.After);
        Assert.Equal(new byte[] { 1 }, (byte[])values[2]!);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.False(published);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Preserves each actual execution budget and caller token across bounded point lookup cleanup.</summary>
    [Theory]
    [MemberData(nameof(BudgetCases))]
    public async Task AcquireAsync_PointGroupLimitsAndCancellation_ReleaseAllCandidateAndResultOwnership(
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
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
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
            },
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
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            if (mode == "cancel")
            {
                await demand.CancelAsync();
            }
            else if (mode == "elapsed")
            {
                clock.Advance();
            }
            else if (mode == "examined")
            {
                while (execution.RemainingTransitions is > 0)
                {
                    execution.AcquireTransition();
                }
            }

            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await range.ReadGroupsAsync(
                    [Property(metadata, nameof(PhysicalRow.Code))],
                    [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1))],
                    demand.Token);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The bounded lookup succeeded."),
            cancellationToken);

        // Assert
        if (mode == "cancel")
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.True(execution.IsOwnedBudgetFailure(Assert.IsType<GraphBudgetExceededException>(failure)));
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Keeps a real point decoder failure primary when the original EF cleanup owner also fails.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointGroupDecoderPrimary_RetainsLaterOriginalOwnerDisposalFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var primary = new InvalidOperationException("actual point mapped decoder failure");
        var cleanup = new InvalidOperationException("actual point EF owner cleanup failure");
        var decoder = new CodeFault(primary);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<PhysicalRow>()
                    .Property(row => row.Code)
                    .HasConversion(
                        new ValueConverter<NativeCode, string>(value => value.Value, value => decoder.Decode(value)));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new PointReadFault("dispose", cleanup);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            decoder.Armed = true;
            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await range.ReadGroupsAsync(
                    [Property(metadata, nameof(PhysicalRow.Code))],
                    [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1))],
                    cancellationToken);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The actual decoder succeeded."),
            cancellationToken);

        // Assert
        Assert.Same(primary, failure);
        var cleanupFailure = Assert.Single(boundary.CleanupFailures);
        Assert.Same(cleanup, cleanupFailure);
        Assert.True(callback.WrapperDisposed);
        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Reuses an observed native key without decoding it back through the Host encoder.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ObservedRawPrimaryKeyPoint_RetainsLossyDecoderProviderIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new ConvertedKeyCodec(true);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureConvertedKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalConvertedRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 101, 'one'), ('alpha', 102, 'two')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(ConvertedPhysicalRow))
            ?? throw new InvalidOperationException("The actual converted physical table is absent.");

        var key = Property(metadata, nameof(ConvertedPhysicalRow.Id));
        var payload = Property(metadata, nameof(ConvertedPhysicalRow.Payload));
        long? decoded = null;
        string? actual = null;
        var matched = false;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(ConvertedPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);
            using var first = await cursor.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine native first row is absent.");

            decoded = ((ConvertedPhysicalKey)first.Value(0, key)!).Value;
            var raw = first.ReadProviderOperand(0, key);
            using var selected = await range.ReadGroupsAsync(
                [payload],
                [new MySqlGraphPhysicalSource.PointGroup(new object?[] { "alpha", raw })],
                cancellationToken);

            if (selected is not null)
            {
                actual = (string)selected.Value(0, payload)!;
                matched = selected.Count == 1 && selected.Matches(0, 0);
            }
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
        AssertRawPointDecoded(failure, decoded, actual, matched, codec);
        AssertProviderPointCommand(database.Probe.Commands);
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void AssertRawPointDecoded(
        Exception? failure,
        long? decoded,
        string? actual,
        bool matched,
        ConvertedKeyCodec codec
    )
    {
        Assert.Null(failure);
        Assert.Equal(10L, decoded);
        Assert.Equal("one", actual);
        Assert.True(matched);
        Assert.Equal(0, codec.Encoded);
        Assert.Equal(2, codec.Decoded);
    }

    private static void AssertProviderPointCommand(
        IReadOnlyList<NativeCommandObservation> commands
    )
    {
        var point = Assert.Single(
            commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Contains(
            point.Parameters,
            parameter => parameter.Name.StartsWith("@point", StringComparison.Ordinal) && parameter.Value is 101L);

        Assert.DoesNotContain("LIMIT", point.Sql, StringComparison.Ordinal);
    }
}
