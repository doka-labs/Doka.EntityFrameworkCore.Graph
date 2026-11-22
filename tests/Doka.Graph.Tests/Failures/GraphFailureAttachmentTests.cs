namespace Doka.Graph.Tests;

/// <summary>Protects failure publication from Host exception callbacks and mutable annotation inputs.</summary>
public sealed class GraphFailureAttachmentTests
{
    [Fact]
    public void Inspect_InspectingAnUnannotatedHostFailure_DoesNotInvokeItsThrowingDataGetter()
    {
        // Arrange
        var primary = new ThrowingDataException(null);

        // Act
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.Null(info);
        Assert.Equal(0, primary.DataReads);
    }

    [Fact]
    public void
        AttachCompletedBoundary_AttachingFacts_PreservesTheOriginalHostFailureWithoutInvokingItsThrowingDataGetter()
    {
        // Arrange
        var cause = new InvalidOperationException("The original Host cause.");
        var primary = new ThrowingDataException(cause);
        var captured = Record.Exception((Action)(() => throw primary));
        var originalStack = primary.StackTrace;
        var cleanup = new InvalidOperationException("Independent cleanup.");

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.HostRollbackRequired, [cleanup]);
        var info = GraphFailures.Inspect(primary);
        var propagated = Record.Exception(() => GraphReadCleanup.Throw(primary));

        // Assert
        Assert.Same(primary, captured);
        Assert.Same(primary, propagated);
        Assert.Same(cause, primary.InnerException);
        Assert.NotNull(originalStack);
        Assert.NotNull(primary.StackTrace);
        Assert.StartsWith(originalStack, primary.StackTrace);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.HostRollbackRequired, info.Disposition);
        Assert.Same(cleanup, Assert.Single(info.CleanupFailures));
        Assert.Equal(0, primary.DataReads);
    }

    [Fact]
    public void AttachCompletedBoundary_ReadOnlyHostData_DoesNotPreventAttachmentAndRemainsUntouched()
    {
        // Arrange
        var cause = new InvalidOperationException("The original cause.");
        var primary = new ReadOnlyDataException(cause);
        var cleanup = new InvalidOperationException("Original cleanup.");

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, [cleanup]);
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.Unknown, info.Disposition);
        Assert.Same(cleanup, Assert.Single(info.CleanupFailures));
        Assert.Same(cause, primary.InnerException);
        Assert.Equal(0, primary.DataReads);
        Assert.True(primary.HostData.IsReadOnly);
        Assert.Single(primary.HostData);
        Assert.Equal("retained", primary.HostData["host"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttachCompletedBoundary_ReattachingToHostFailures_PreservesEarlierSnapshotsAndExactCleanupObjects(
        bool readOnly
    )
    {
        // Arrange
        var cause = new InvalidOperationException("The original cause.");
        ObservedDataException primary = readOnly
            ? new ReadOnlyDataException(cause)
            : new ThrowingDataException(cause);

        var firstCleanup = new InvalidOperationException("Earlier cleanup.");
        var laterCleanup = new AggregateException(new InvalidOperationException("An opaque Host cleanup cause."));
        var supplied = new List<Exception> { firstCleanup };
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.HostRollbackRequired, supplied);
        var earlier = GraphFailures.Inspect(primary)!;

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.HostAlreadyRolledBack, [laterCleanup]);
        supplied.Clear();
        var current = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(current);
        Assert.NotSame(earlier, current);
        Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, current.Disposition);
        Assert.Same(laterCleanup, Assert.Single(current.CleanupFailures));
        Assert.Equal(GraphRollbackDisposition.HostRollbackRequired, earlier.Disposition);
        Assert.Same(firstCleanup, Assert.Single(earlier.CleanupFailures));
        Assert.Same(cause, primary.InnerException);
        Assert.Equal(0, primary.DataReads);
    }

    [Theory]
    [InlineData(0, "disposition")]
    [InlineData(1, "cleanupFailures")]
    [InlineData(2, "cleanupFailures")]
    public void AttachCompletedBoundary_InvalidReplacement_LeavesThePriorHostFailureAnnotationIntact(
        int variant,
        string parameterName
    )
    {
        // Arrange
        var primary = new ThrowingDataException(null);
        var cleanup = new InvalidOperationException("Retained cleanup.");
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, [cleanup]);
        var previous = GraphFailures.Inspect(primary)!;
        var disposition = variant is 0
            ? (GraphRollbackDisposition)int.MaxValue
            : GraphRollbackDisposition.ScopeRolledBackHostUsable;

        IReadOnlyList<Exception>? replacement = variant switch
        {
            1 => null,
            2 => new Exception[] { null! },
            _ => Array.Empty<Exception>(),
        };

        // Act
        var error = Record.Exception(() => GraphFailures.AttachCompletedBoundary(primary, disposition, replacement!));
        var current = GraphFailures.Inspect(primary);

        // Assert
        Assert.Equal(
            parameterName,
            Assert.IsType<ArgumentException>(error, exactMatch: false)
                .ParamName);

        Assert.Same(previous, current);
        Assert.Equal(GraphRollbackDisposition.Unknown, previous.Disposition);
        Assert.Same(cleanup, Assert.Single(previous.CleanupFailures));
        Assert.Equal(0, primary.DataReads);
    }

    [Fact]
    public void AttachCompletedBoundary_HostEqualityAndHashCallbacks_CannotMergeOrInterceptExceptionIdentity()
    {
        // Arrange
        var first = new HostileIdentityException();
        var second = new HostileIdentityException();
        var firstCleanup = new InvalidOperationException("First cleanup.");
        var secondCleanup = new InvalidOperationException("Second cleanup.");

        // Act
        GraphFailures.AttachCompletedBoundary(first, GraphRollbackDisposition.HostRollbackRequired, [firstCleanup]);
        GraphFailures.AttachCompletedBoundary(second, GraphRollbackDisposition.HostAlreadyRolledBack, [secondCleanup]);
        var firstInfo = GraphFailures.Inspect(first);
        var secondInfo = GraphFailures.Inspect(second);

        // Assert
        Assert.NotNull(firstInfo);
        Assert.NotNull(secondInfo);
        Assert.NotSame(firstInfo, secondInfo);
        Assert.Equal(GraphRollbackDisposition.HostRollbackRequired, firstInfo.Disposition);
        Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, secondInfo.Disposition);
        Assert.Same(firstCleanup, Assert.Single(firstInfo.CleanupFailures));
        Assert.Same(secondCleanup, Assert.Single(secondInfo.CleanupFailures));
        Assert.Equal(0, first.IdentityCalls);
        Assert.Equal(0, second.IdentityCalls);
    }

    /// <summary>Counts access to Host-owned virtual Data without exposing it to the graph implementation.</summary>
    private abstract class ObservedDataException : Exception
    {
        protected ObservedDataException(
            Exception? cause
        ) : base("Host-owned failure.", cause) { }

        internal int DataReads { get; private set; }

        protected void RecordDataRead() => DataReads++;
    }

    /// <summary>Models a legitimate Host callback that fails if Graph consults its virtual dictionary.</summary>
    private sealed class ThrowingDataException : ObservedDataException
    {
        public ThrowingDataException(
            Exception? cause
        )
            : base(cause) { }

        public override IDictionary Data
        {
            get
            {
                RecordDataRead();

                throw new InvalidOperationException("The Host Data getter must not be invoked.");
            }
        }
    }

    /// <summary>Returns immutable Host data; Graph must retain its own attachment outside that dictionary.</summary>
    private sealed class ReadOnlyDataException : ObservedDataException
    {
        public ReadOnlyDataException(
            Exception? cause
        )
            : base(cause) { }

        internal IDictionary HostData { get; } =
            new ReadOnlyDictionary<string, object>(
                new Dictionary<string, object> { ["host"] = "retained" });

        public override IDictionary Data
        {
            get
            {
                RecordDataRead();

                return HostData;
            }
        }
    }

    /// <summary>Rejects value-based key handling so attachment must use exact exception identity.</summary>
    private sealed class HostileIdentityException : Exception
    {
        internal int IdentityCalls { get; private set; }

        public override bool Equals(
            object? obj
        )
        {
            IdentityCalls++;

            throw new InvalidOperationException("Host exception equality must not be invoked.");
        }

        public override int GetHashCode()
        {
            // WHY: This fault-injection double records forbidden hashing before throwing; ordinary value hashing is
            // not implemented.
            // ReSharper disable once NonReadonlyMemberInGetHashCode
            IdentityCalls++;

            throw new InvalidOperationException("Host exception hashing must not be invoked.");
        }
    }
}
