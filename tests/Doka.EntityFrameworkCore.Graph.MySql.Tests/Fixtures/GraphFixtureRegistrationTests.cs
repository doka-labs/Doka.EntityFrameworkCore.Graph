using ThreadState = System.Threading.ThreadState;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Prevents registration from escaping the database owner's actual disposal snapshot.</summary>
public sealed class GraphFixtureRegistrationTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses an assembly-owned server with a separate database for each ownership schedule.</summary>
    /// <param name="fixture">Owns the selected server and independently claimed test databases.</param>
    public GraphFixtureRegistrationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Rejects a context that passed initial admission but acquired the gate after disposal.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RegisterAfterSnapshotAsync_ContextRegistration_CannotCrossTheDisposalSnapshot(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = new DbContext(new DbContextOptionsBuilder().Options);

        // Act
        var failure = await RegisterAfterSnapshotAsync(
            database,
            () => database.TrackContext(context),
            cancellationToken);

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.DoesNotContain(context, ReadField<List<DbContext>>(database, "_contexts"));
    }

    /// <summary>Rejects a pool key that passed initial admission but acquired the gate after disposal.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RegisterAfterSnapshotAsync_PoolRegistration_CannotCrossTheDisposalSnapshot(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder();

        // WHY: Warm native option/type initialization without registering a pool; on the worker,
        // immutable connection metadata is read synchronously before the only blocking gate.
        database.ConfigureAutomaticOptions(new DbContextOptionsBuilder(), pooling: false, reset: true);

        // Act
        var failure = await RegisterAfterSnapshotAsync(
            database,
            () => database.ConfigureAutomaticOptions(options, pooling: true, reset: true),
            cancellationToken);

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Empty(ReadField<HashSet<string>>(database, "_pools"));
    }

    /// <summary>Establishes disposal after initial admission and before the actual registration gate opens.</summary>
    private static async Task<Exception?> RegisterAfterSnapshotAsync(
        NativeDatabase database,
        Action register,
        CancellationToken cancellationToken
    )
    {
        var completion = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() => completion.SetResult(Record.Exception(register)))
        {
            IsBackground = true,
        };

        var started = false;
        Task? disposal = null;

        try
        {
            WithActualGate(
                ReadField<object>(database, "_gate"),
                () =>
                {
                    worker.Start();
                    started = true;
                    WaitUntilRegistrationBlocks(worker, cancellationToken);

                    // WHY: Disposal sets its flag and snapshots under the same reentrant gate
                    // before its first asynchronous cleanup. Release this gate before joining IO.
                    disposal = database
                        .DisposeAsync()
                        .AsTask();
                });

            return await completion.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            if (started)
            {
                // WHY: The gate has been released; the borrowed registration must end even when
                // its consumer cancels, before caller-owned context/options leave their scope.
                worker.Join();
            }

            if (disposal is not null)
            {
                // WHY: Database teardown is already started and must finish without request cancellation.
                await disposal;
            }
        }
    }

    /// <summary>Observes the worker's only blocking point without a sleep or elapsed-time acceptance bound.</summary>
    private static void WaitUntilRegistrationBlocks(
        Thread worker,
        CancellationToken cancellationToken
    )
    {
        var spinner = new SpinWait();

        // WHY: Both prepared registration paths do only synchronous guards/metadata reads before
        // entering the held gate. The worker has no readiness event, IO, or other wait in that prefix.
        while ((worker.ThreadState & ThreadState.WaitSleepJoin) is 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!worker.IsAlive)
            {
                throw new InvalidOperationException("The registration did not reach its database ownership gate.");
            }

            spinner.SpinOnce();
        }
    }

    /// <summary>Uses the actual gate protocol in both the original and corrected fixture source.</summary>
    private static void WithActualGate(
        object gate,
        Action action
    )
    {
        if (gate is Lock typedGate)
        {
            lock (typedGate)
            {
                action();
            }

            return;
        }

        // WHY: The original fixture used Monitor; this branch lets the adversarial regression
        // exercise that exact pre-fix schedule rather than fail merely because the field type changed.
        lock (gate)
        {
            action();
        }
    }

    /// <summary>Observes existing ownership state without adding test-only knobs to the shared fixture.</summary>
    private static T ReadField<T>(
        NativeDatabase database,
        string name
    )
        where T : class
    {
        var field = typeof(NativeDatabase).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The fixture ownership field is missing.");

        // WHY: The type pattern binds the checked value directly; an 'as' cast would hide the type test.
        // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
        return field.GetValue(database) is T value
            ? value
            : throw new InvalidOperationException("The fixture ownership field has an unexpected type.");
    }
}
