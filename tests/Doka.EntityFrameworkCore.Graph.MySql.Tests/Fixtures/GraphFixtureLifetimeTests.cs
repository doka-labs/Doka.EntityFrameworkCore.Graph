namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks fixture cancellation against the pinned framework's actual context transitions.</summary>
public sealed class GraphFixtureLifetimeTests
{
    /// <summary>Run cancellation reaches shared startup after xUnit disposes its initialization snapshot.</summary>
    [Fact]
    public async Task CancelAsync_RunCancellation_ReachesTheFixtureAfterInitializationContextDisposal()
    {
        // WHY: Each synthetic framework context stays inside its own execution flow. The real
        // test context is inherited into Task.Run and is never modified or disposed in the parent.
        await Task.Run(
            async () =>
            {
                // Arrange
                var assembly = (IXunitTestAssembly)TestContext.Current.TestAssembly!;
                using var runCancellation = new CancellationTokenSource();
                TestContext.SetForTestAssembly(assembly, TestEngineStatus.Initializing, runCancellation.Token);
                using var initializationContext = (TestContext)TestContext.Current;
                var initializationCancellationToken = initializationContext.CancellationToken;
                await using var fixture = new GraphDatabaseFixture();
                await fixture.InitializeAsync();
                TestContext.SetForTestAssembly(assembly, TestEngineStatus.Running, runCancellation.Token);
                using var runningContext = (TestContext)TestContext.Current;

                // WHY: Dispose the obsolete initialization snapshot before proving fixture startup follows the
                // running assembly context instead.
                // ReSharper disable once DisposeOnUsingVariable
                initializationContext.Dispose();
                ((INotifyTestAssemblyLifecycle)fixture).OnTestAssemblyStarting(assembly);
                var startupCancellationToken = ReadStartupToken(fixture);

                // Act
                await runCancellation.CancelAsync();

                // Assert
                Assert.False(initializationCancellationToken.IsCancellationRequested);
                Assert.True(startupCancellationToken.IsCancellationRequested);
            },
            TestContext.Current.CancellationToken);
    }

    /// <summary>Fixture teardown cancels pending startup after the framework's running snapshot ends.</summary>
    [Fact]
    public async Task DisposeAsync_FixtureTeardown_CancelsStartupAfterRunningContextDisposal()
    {
        await Task.Run(
            async () =>
            {
                // Arrange
                var assembly = (IXunitTestAssembly)TestContext.Current.TestAssembly!;
                using var runCancellation = new CancellationTokenSource();
                TestContext.SetForTestAssembly(assembly, TestEngineStatus.Initializing, runCancellation.Token);
                using var initializationContext = (TestContext)TestContext.Current;
                await using var fixture = new GraphDatabaseFixture();
                await fixture.InitializeAsync();
                TestContext.SetForTestAssembly(assembly, TestEngineStatus.Running, runCancellation.Token);
                using var runningContext = (TestContext)TestContext.Current;

                // WHY: Dispose the obsolete initialization snapshot before proving fixture startup follows the
                // running assembly context instead.
                // ReSharper disable once DisposeOnUsingVariable
                initializationContext.Dispose();
                ((INotifyTestAssemblyLifecycle)fixture).OnTestAssemblyStarting(assembly);
                var startupCancellationToken = ReadStartupToken(fixture);
                ((INotifyTestAssemblyLifecycle)fixture).OnTestAssemblyFinished(assembly);

                // WHY: Dispose the finished running-context snapshot before fixture teardown proves startup
                // cancellation is independently owned.
                // ReSharper disable once DisposeOnUsingVariable
                runningContext.Dispose();

                // Act
                // WHY: Trigger fixture teardown before checking it cancels startup without cancelling the externally
                // owned test run.
                // ReSharper disable once DisposeOnUsingVariable
                await fixture.DisposeAsync();

                // Assert
                Assert.False(runCancellation.IsCancellationRequested);
                Assert.True(startupCancellationToken.IsCancellationRequested);
            },
            TestContext.Current.CancellationToken);
    }

    /// <summary>Reads the token consumed by the startup factory without adding a fixture API for tests.</summary>
    private static CancellationToken ReadStartupToken(
        GraphDatabaseFixture fixture
    )
    {
        // WHY: This focused regression pins resource ownership; a public test-only fixture knob
        // would make production-style fixture code carry another declared configuration surface.
        var field = typeof(GraphDatabaseFixture).GetField(
                "_lifetimeToken",
                BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The fixture startup token field is missing.");

        return (CancellationToken)(field.GetValue(fixture)
            ?? throw new InvalidOperationException("The fixture startup token was not initialized."));
    }
}
