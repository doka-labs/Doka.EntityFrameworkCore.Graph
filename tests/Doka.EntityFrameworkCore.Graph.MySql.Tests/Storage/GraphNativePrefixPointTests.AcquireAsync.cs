namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePrefixPointTests
{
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
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Contains(
            point.Parameters,
            parameter => parameter.Name.StartsWith("@point", StringComparison.Ordinal) && parameter.Value is 7L);

        Assert.Contains(point.Parameters, parameter => parameter is { Name: "@guard0", Value: 7L });

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

                    // WHY: Record.Exception reads frame inline, before the range and either frame are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    frame,
                    other));
            }
            else if (mode is "frame")
            {
                // WHY: These rejection checks run inline before the range and either frame are disposed.
                // ReSharper disable once AccessToDisposedClosure
                failure = Record.Exception(() => range.PrefixPoint(

                    // WHY: Record.Exception reads the other frame inline, before the range and either frame are
                    // disposed.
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
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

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

                // WHY: Record.Exception reads frame inside the live range and frame scopes.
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
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
