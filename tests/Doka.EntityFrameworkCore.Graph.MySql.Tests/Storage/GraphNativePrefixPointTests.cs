namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Replays a held range's native predicate input without pretending it came from a data row.</summary>
public sealed class GraphNativePrefixPointTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativePrefixPointTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Retains the bound prefix even when no source row exists.</summary>
    public static TheoryData<string, bool> Ranges
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Checks exact property, range, frame and live-owner authority.</summary>
    public static TheoryData<string, string> Owners
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "property",
                        "range",
                        "frame",
                        "dispose",
                        "uncaptured",
                    })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses the originally converted native key for both the held prefix and the complete point.</summary>
    [Theory]
    [MemberData(nameof(Ranges))]
    public async Task AcquireAsync_PrefixPointInput_PreservesOriginalNativeValueWithoutARowWitness(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new PrefixCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, empty, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(PrefixRow))!;
        var scope = metadata.FindProperty(nameof(PrefixRow.Scope))!;
        var payload = metadata.FindProperty(nameof(PrefixRow.Payload))!;
        string? actual = null;
        var matched = false;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [scope] = new PrefixKey(7) },
            cancellationToken))
        {
            var input = range.PrefixPoint(frame, scope);
            using var page = await range.ReadGroupsAsync(
                [payload],
                [new MySqlGraphPhysicalSource.PointGroup(new object?[] { input, 1L })],
                cancellationToken);

            if (page is not null)
            {
                actual = (string)page.Value(0, payload)!;
                matched = page.Count == 1 && page.Matches(0, 0);
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            empty
                ? null
                : "inside",
            actual);

        Assert.Equal(!empty, matched);
        Assert.Equal(1, codec.Encoded);
        var point = Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "__doka_matches",
                StringComparison.Ordinal));

        Assert.Contains(
            point.Parameters,
            parameter => parameter.Name.StartsWith("@point", StringComparison.Ordinal)
                && parameter.Value is 7L);

        Assert.Contains(
            point.Parameters,
            parameter => parameter is { Name: "@guard0", Value: 7L });

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects laundering an authenticated predicate input into another physical point owner.</summary>
    [Theory]
    [MemberData(nameof(Owners))]
    public async Task AcquireAsync_PrefixPointInput_RequiresItsExactCapturedPropertyAndOriginalRange(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new PrefixCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await OpenAsync(otherContext, otherExecution, otherBoundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(PrefixRow))!;
        var scope = metadata.FindProperty(nameof(PrefixRow.Scope))!;
        var other = metadata.FindProperty(nameof(PrefixRow.Other))!;
        var payload = metadata.FindProperty(nameof(PrefixRow.Payload))!;
        Exception? failure;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [scope] = new PrefixKey(7) },
            cancellationToken))
        {
            var input = range.PrefixPoint(frame, scope);
            if (mode is "range")
            {
                using var second = await MySqlGraphPhysicalSource.AcquireAsync(
                    frame,
                    metadata,
                    new Dictionary<IProperty, object?>(),
                    cancellationToken);

                failure = await Record.ExceptionAsync(async () =>
                {
                    using var page = await second.ReadGroupsAsync(
                        [payload],
                        [new MySqlGraphPhysicalSource.PointGroup(new object?[] { input, 1L })],
                        cancellationToken);
                });
            }
            else if (mode is "uncaptured")
            {
                // WHY: These rejection checks run inline before the range and either frame are disposed.
                // ReSharper disable once AccessToDisposedClosure
                failure = Record.Exception(() => range.PrefixPoint(

                    // ReSharper disable once AccessToDisposedClosure
                    frame,
                    other));
            }
            else if (mode is "frame")
            {
                // WHY: These rejection checks run inline before the range and either frame are disposed.
                // ReSharper disable once AccessToDisposedClosure
                failure = Record.Exception(() => range.PrefixPoint(

                    // ReSharper disable once AccessToDisposedClosure
                    otherFrame,
                    scope));
            }
            else if (mode is "dispose")
            {
                // WHY: The Act phase deliberately closes range before failure = Record.Exception(() =>
                // input.Parameter(scope, "closed")); and the subsequent native-state/cleanup assertions; the using
                // declaration remains a failure-path owner if the Act phase throws.
                // ReSharper disable once DisposeOnUsingVariable
                range.Dispose();
                failure = Record.Exception(() => input.Parameter(scope, "closed"));
            }
            else
            {
                failure = Record.Exception(() => input.Parameter(other, "alias"));
            }
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The false point owner passed."),
            cancellationToken);

        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        Assert.NotNull(failure);
        if (mode is "dispose")
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }
        else if (mode is "frame")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);
        }

        Assert.Equal(1, codec.Encoded);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "__doka_matches",
                StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(otherBoundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Same(otherHost, otherContext.Database.CurrentTransaction);
    }

    /// <summary>A native NULL predicate input cannot become a complete nonnull primary-key coordinate.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ConvertedNativeNullPrefix_CannotMintAPrimaryKeyPointInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new PrefixCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, codec, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(PrefixRow))!;
        var scope = metadata.FindProperty(nameof(PrefixRow.Scope))!;
        Exception? failure;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [scope] = new PrefixKey(7) },
            cancellationToken))
        {
            // WHY: Record.Exception completes this native-prefix check inside the live range and frame scopes.
            // ReSharper disable once AccessToDisposedClosure
            failure = Record.Exception(() => range.PrefixPoint(

                // ReSharper disable once AccessToDisposedClosure
                frame,
                scope));
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("A NULL point input passed."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(1, codec.Encoded);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "__doka_matches",
                StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static void Configure(
        ModelBuilder model,
        PrefixCodec codec,
        bool nativeNull = false
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<PrefixRow>();
        row
            .ToTable("PrefixPointRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Id)
            .ValueGeneratedNever();

        if (nativeNull)
        {
            row
                .Property(value => value.Scope)
                .HasConversion(
                    new ValueConverter<PrefixKey, long?>(
                        value => codec.EncodeNull(value),
                        value => new PrefixKey(value ?? 0)))
                .HasColumnType("bigint");
        }
        else
        {
            row
                .Property(value => value.Scope)
                .HasConversion(
                    new ValueConverter<PrefixKey, long>(
                        value => codec.Encode(value),
                        value => new PrefixKey(value)))
                .HasColumnType("bigint");
        }

        row
            .Property(value => value.Other)
            .HasConversion(
                new ValueConverter<PrefixKey, long>(
                    value => codec.Encode(value),
                    value => new PrefixKey(value)))
            .HasColumnType("bigint");

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        bool empty,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        await seed.Database.ExecuteSqlRawAsync(
            """INSERT INTO `PrefixPointRows` (`Scope`, `Id`, `Other`, `Payload`) VALUES (8, 1, 0, 'outside')""",
            cancellationToken);

        if (!empty)
        {
            await seed.Database.ExecuteSqlRawAsync(
                """INSERT INTO `PrefixPointRows` (`Scope`, `Id`, `Other`, `Payload`) VALUES (7, 1, 0, 'inside')""",
                cancellationToken);
        }
    }

    private static ValueTask<MySqlGraphMutationScope> OpenAsync(
        NativeContext context,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationScope.OpenAsync(
        context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding,
        execution,
        boundary,
        cancellationToken);

    private readonly record struct PrefixKey(long Value);

    private sealed class PrefixCodec
    {
        internal int Encoded { get; private set; }

        internal long Encode(
            PrefixKey value
        ) => value.Value
            + (Encoded++ == 0
                ? 0
                : 1);

        // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
        // ReSharper disable UnusedParameter.Local
        internal long? EncodeNull(
            PrefixKey value
        )
        {
            Encoded++;

            return null;
        }

        // ReSharper restore UnusedParameter.Local

        internal void Reset() => Encoded = 0;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixRow : INativeHostEntity
    {
        public PrefixRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public PrefixKey Scope { get; set; }
        public long Id { get; set; }
        public PrefixKey Other { get; set; }
        public string Payload { get; set; } = string.Empty;
    }
}
