namespace Doka.Graph.Tests;

public sealed partial class GraphFailureContractTests
{
    [Theory]
    [InlineData(GraphRollbackDisposition.NoRollbackNeededHostUsable)]
    [InlineData(GraphRollbackDisposition.ScopeRolledBackHostUsable)]
    [InlineData(GraphRollbackDisposition.HostRollbackRequired)]
    [InlineData(GraphRollbackDisposition.HostAlreadyRolledBack)]
    [InlineData(GraphRollbackDisposition.Unknown)]
    public void AttachCompletedBoundary_CompletedBoundary_RetainsEachExplicitDisposition(
        GraphRollbackDisposition disposition
    )
    {
        // Arrange
        var primary = new InvalidOperationException("Host failure.");

        // Act
        GraphFailures.AttachCompletedBoundary(primary, disposition, Array.Empty<Exception>());
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(info);
        Assert.Equal(disposition, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.IsType<InvalidOperationException>(primary);
    }

    [Fact]
    public void AttachCompletedBoundary_CleanupSnapshot_PreservesOrderDuplicatesAndOpaqueAggregateIdentity()
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        var first = new InvalidOperationException("First cleanup.");
        var nested = new AggregateException(new InvalidOperationException("Host-owned nested failure."));
        List<Exception> failures =
        [
            first,
            nested,
            first,
        ];

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.HostRollbackRequired, failures);
        failures.Clear();
        failures.Add(new InvalidOperationException("Later caller mutation."));
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(info);
        Assert.Collection(
            info.CleanupFailures,
            value => Assert.Same(first, value),
            value => Assert.Same(nested, value),
            value => Assert.Same(first, value));

        Assert.Null(primary.InnerException);
    }

    [Fact]
    public void AttachCompletedBoundary_ANewCompletedBoundary_DoesNotMutateAnEarlierCapturedSnapshot()
    {
        // Arrange
        var primary = new InvalidOperationException("Reused primary.");
        var cleanup = new InvalidOperationException("Earlier cleanup.");
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.HostRollbackRequired,
            new[] { cleanup });

        var earlier = GraphFailures.Inspect(primary)!;

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var current = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(current);
        Assert.NotSame(earlier, current);
        Assert.Equal(GraphRollbackDisposition.Unknown, current.Disposition);
        Assert.Empty(current.CleanupFailures);
        Assert.Equal(GraphRollbackDisposition.HostRollbackRequired, earlier.Disposition);
        Assert.Same(cleanup, Assert.Single(earlier.CleanupFailures));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(int.MaxValue)]
    public void AttachCompletedBoundary_InvalidDisposition_DoesNotReplacePreviouslyCompletedFacts(
        int value
    )
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var before = GraphFailures.Inspect(primary);

        // Act
        var error = Record.Exception(() => GraphFailures.AttachCompletedBoundary(
            primary,
            (GraphRollbackDisposition)value,
            Array.Empty<Exception>()));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("disposition", failure.ParamName);
        Assert.Same(before, GraphFailures.Inspect(primary));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttachCompletedBoundary_InvalidCleanupSnapshot_DoesNotReplacePreviouslyCompletedFacts(
        bool nullEntry
    )
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        IReadOnlyList<Exception>? cleanup = nullEntry
            ? new Exception[] { null! }
            : null;

        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var before = GraphFailures.Inspect(primary);

        // Act
        var error = Record.Exception(() => GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            cleanup!));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error, exactMatch: false);
        Assert.Equal("cleanupFailures", failure.ParamName);
        Assert.Same(before, GraphFailures.Inspect(primary));
    }

    [Fact]
    public void AttachCompletedBoundary_Attachment_RejectsNullPrimary()
    {
        // Arrange
        const GraphRollbackDisposition disposition = GraphRollbackDisposition.Unknown;

        // Act
        var error = Record.Exception(() =>
            GraphFailures.AttachCompletedBoundary(null!, disposition, Array.Empty<Exception>()));

        // Assert
        var failure = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("exception", failure.ParamName);
    }

    [Fact]
    public void AttachCompletedBoundary_Cancellation_RemainsTheSameOriginalWithItsTokenStackAndAttachedCleanup()
    {
        // Arrange
        using var cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        cancellation.Cancel();
        var primary = Assert.IsType<OperationCanceledException>(

            // WHY: Record.Exception observes cancellation synchronously before the cancellation source is disposed.
            // ReSharper disable once AccessToDisposedClosure
            Record.Exception(() => ThrowCancellation(cancellation)));

        var originalStack = primary.StackTrace;
        var cleanup = new InvalidOperationException("Cleanup after cancellation.");

        // Act
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.HostRollbackRequired,
            new[] { cleanup });

        var error = Record.Exception(() => GraphReadCleanup.Throw(primary));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(cancellation.Token, primary.CancellationToken);
        Assert.NotNull(originalStack);
        Assert.NotNull(primary.StackTrace);
        Assert.StartsWith(originalStack, primary.StackTrace);
        Assert.Same(cleanup, Assert.Single(GraphFailures.Inspect(primary)!.CleanupFailures));
    }

    [Fact]
    public void AttachCompletedBoundary_NativeShapedPrimary_RetainsItsTypeIdentityAndCleanupWithoutAnAggregateWrapper()
    {
        // Arrange
        var primary = new ProbeProviderException();
        var cleanup = new InvalidOperationException("Independent native cleanup.");

        // Act
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.HostAlreadyRolledBack,
            new[] { cleanup });

        var error = Record.Exception(() => GraphReadCleanup.Throw(primary));

        // Assert
        Assert.Same(primary, Assert.IsType<ProbeProviderException>(error));
        Assert.IsType<DbException>(error, exactMatch: false);
        var info = GraphFailures.Inspect(primary)!;
        Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, info.Disposition);
        Assert.Same(cleanup, Assert.Single(info.CleanupFailures));
    }
}
