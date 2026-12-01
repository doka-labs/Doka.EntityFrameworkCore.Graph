namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    /// <summary>Ignores Host reader substitutions while preserving actual original-owner cleanup failures.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task
        MutationObservationAsync_HostMemberReader_ControlsCannotOverrideNativeValuesOrOriginalOwnerCleanup(
            string target,
            bool mutation,
            string schedule
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Exception? primary = schedule switch
        {
            "read" => new InvalidOperationException("Original finite member observation failure."),
            "cancel" => new OperationCanceledException("Original finite member cancellation.", cancellationToken),
            _ => null,
        };

        var cleanup = schedule is "cleanup"
            ? new IOException("Independent native finite reader cleanup failure.")
            : null;

        var interceptor = new MemberFault(primary, cleanup, schedule == "truncated");
        await using var owned = await CreateAsync(target, "enum", false, interceptor, cancellationToken);
        var context = owned.Context;
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        interceptor.Armed = true;

        // Act
        var observed = mutation
            ? await MutationObservationAsync(binding, execution, boundary, cancellationToken, cancellationToken)
            : await ReadObservationAsync(binding, execution, cancellationToken);

        var recorded = boundary.CleanupFailures.ToArray();
        var live = await CountGraphsAsync(context, cancellationToken);

        // Assert
        if (schedule is "cleanup")
        {
            Assert.Same(cleanup, observed.Failure);
            Assert.Null(observed.Columns);
        }
        else
        {
            Assert.Null(observed.Failure);
            Assert.Equal(
                owned.Labels,
                Assert.Single(
                        Assert.IsType<MySqlGraphNativeColumnFacts.Column[]>(
                            observed.Columns))
                    .FiniteMembers);
        }

        var reader = Assert.IsType<MemberFaultReader>(interceptor.Reader);
        Assert.Empty(recorded);
        Assert.Equal(0, reader.ReadCalls);
        Assert.Equal(0, reader.NextResultCalls);
        Assert.False(reader.NativeReadStarted);
        Assert.True(reader.InnerDisposed);
        Assert.Equal(1, reader.Disposals);
        Assert.Equal(0, live);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }

    /// <summary>Preserves real provided-token cancellation and independent original-reader disposal failure.</summary>
    [Theory]
    [MemberData(nameof(CancellationOwners))]
    public async Task MutationObservationAsync_ProvidedTokenCancellation_PreservesEachActualCleanupOwner(
        string target,
        bool mutation
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = operation.Token;
        var cleanup = new IOException("Independent original reader cleanup after actual token cancellation.");
        var interceptor = new MemberFault(null, cleanup, false, cancellation: operation);
        await using var owned = await CreateAsync(target, "enum", false, interceptor, cleanupCancellationToken);
        var context = owned.Context;
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cleanupCancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        interceptor.Armed = true;

        // Act
        var observed = mutation
            ? await MutationObservationAsync(binding, execution, boundary, cancellationToken, cleanupCancellationToken)
            : await ReadObservationAsync(binding, execution, cancellationToken);

        var recorded = boundary.CleanupFailures.ToArray();
        var live = await CountGraphsAsync(context, cleanupCancellationToken);

        // Assert
        Assert.True(operation.IsCancellationRequested);
        Assert.Null(observed.Columns);

        if (mutation)
        {
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(observed.Failure, exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanup, Assert.Single(recorded));
            Assert.Same(observed.Failure, boundary.PrimaryFailure);
        }
        else
        {
            var combined = Assert.IsType<AggregateException>(observed.Failure);
            Assert.Equal(2, combined.InnerExceptions.Count);
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(combined.InnerExceptions[0], exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanup, combined.InnerExceptions[1]);
            Assert.Empty(recorded);
        }

        var reader = Assert.IsType<MemberFaultReader>(interceptor.Reader);
        Assert.Equal(0, reader.ReadCalls);
        Assert.Equal(0, reader.NextResultCalls);
        Assert.True(reader.InnerDisposed);
        Assert.Equal(1, reader.Disposals);
        Assert.Equal(0, live);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
    }
}
