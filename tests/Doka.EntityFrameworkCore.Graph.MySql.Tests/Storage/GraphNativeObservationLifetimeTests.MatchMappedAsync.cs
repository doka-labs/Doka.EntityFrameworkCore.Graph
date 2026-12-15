namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeObservationLifetimeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects same-frame advancement before it can mutate the ready boundary or release its gates.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task MatchMappedAsync_PendingNativeScalar_KeepsAnExistingMarkerAndScopeOwned(
        string target,
        string path,
        string action
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var suspended = new ScalarSuspension();
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is absent.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native instance locator is absent.");

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [key] = 702L },
            cancellationToken);

        range.RequireCurrent(frame);
        var readyBeforeObservation = boundary.HasQualifiedRollbackMarker;
        var closedBeforeObservation = database.Probe.OpenReaders == 0;
        var mapping = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native text mapping is absent.");

        var graphKey = binding.Descriptor.Sources.First(source => source.GraphKey is not null)
                .GraphKey
            ?? throw new InvalidOperationException("The actual graph operand has no canonical key.");

        var primary = new IOException("The callback attempted to compensate a pending native observation.");
        var accepted = false;
        suspended.Armed = true;

        // Act
        var pending = Record
            .ExceptionAsync(async () =>
            {
                accepted = path == "equality"
                    ? await MySqlGraphNativeLiteralEquality.MatchMappedAsync(

                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        frame,
                        mapping,
                        null,
                        "same",
                        "same",
                        cancellationToken)
                    : await MySqlGraphNativeLiteralEquality.CompareKeysAsync(

                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        frame,
                        graphKey,
                        [702L],
                        [702L],
                        cancellationToken)
                    == 0;
            })
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException(
                "The actual native scalar did not reach its suspended callback.",
                await pending);
        }

        var attempt = Record
            .ExceptionAsync(async () =>
            {
                switch (action)
                {
                    case "effect":
                        boundary.RecordPossibleEffect();
                        break;
                    case "complete":
                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompleteAsync(cancellationToken);
                        break;
                    case "compensate":
                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompensateAsync(primary, cancellationToken);
                        break;
                    case "dispose":
                        // WHY: The competing lifecycle actor and pending observation are both awaited before final
                        // resource teardown.
                        // WHY: Frame is explicitly released at the selected test transition and again on the final
                        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path
                        // using owner.
                        // ReSharper disable once AccessToDisposedClosure
                        // ReSharper disable once DisposeOnUsingVariable
                        await frame.DisposeAsync();
                        break;
                    default:
                        throw new InvalidOperationException("The actual lifecycle action is absent.");
                }
            })
            .AsTask();

        var completedBeforeRelease = attempt.IsCompleted;
        var releasedWhilePending = boundary.GatesReleased;
        var markerReleasedWhilePending = boundary.MarkerReleased;
        var effectsWhilePending = boundary.EffectsMayHaveDispatched;
        var primaryWhilePending = boundary.PrimaryFailure;
        suspended.Release.TrySetResult(true);
        var observationFailure = await pending;
        var attemptFailure = await attempt;

        // WHY: The Act phase deliberately closes range before Exception? finalizationFailure = null; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        Exception? finalizationFailure = null;

        if (!boundary.GatesReleased)
        {
            finalizationFailure = await Record.ExceptionAsync(async () =>
            {
                if (observationFailure is null
                    && boundary.PrimaryFailure is null)
                {
                    await frame.CompleteAsync(cancellationToken);
                }
                else
                {
                    await frame.CompensateAsync(
                        boundary.PrimaryFailure ?? observationFailure ?? primary,
                        CancellationToken.None);
                }
            });
        }

        // WHY: This explicit frame.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var disposalFailure = await Record.ExceptionAsync(async () => await frame.DisposeAsync());
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(readyBeforeObservation);
        Assert.True(closedBeforeObservation);
        Assert.True(suspended.NativeCommand);
        Assert.Equal(1, suspended.Calls);
        Assert.True(completedBeforeRelease);
        Assert.False(releasedWhilePending);
        Assert.False(markerReleasedWhilePending);
        Assert.False(effectsWhilePending);
        Assert.Null(primaryWhilePending);

        if (action == "effect")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(attemptFailure)
                    .Reason);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(attemptFailure);
        }

        Assert.Null(observationFailure);
        Assert.True(accepted);
        Assert.True(
            Assert.IsType<MySqlDataReader>(suspended.NativeReader)
                .IsClosed);

        Assert.Null(finalizationFailure);
        Assert.Null(disposalFailure);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
