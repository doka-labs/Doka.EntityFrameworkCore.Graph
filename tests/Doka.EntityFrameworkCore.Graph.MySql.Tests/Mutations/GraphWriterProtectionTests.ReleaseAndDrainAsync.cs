namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    /// <summary>Preserves the native origin when completed-holder rollback and native drain also fail.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReleaseAndDrainAsync_Cleanup_PreservesPrimaryNativeFaultAndIndependentReleaseAndDrainFailures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.Default, cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(writer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(cancellationToken);
        var primary = await Record.ExceptionAsync(() => host.Database.ExecuteSqlInterpolatedAsync(

            // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
            // ReSharper disable once StringLiteralAsInterpolationArgument
            $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
            cancellationToken));

        var pending = writer.Database.ExecuteSqlRawAsync(
            "SELECT `Id` FROM `WriterProtectionMissing`",
            cancellationToken);

        var drain = await Record.ExceptionAsync(async () => await pending);

        // WHY: A completed native holder models an independently lost cleanup right, rather than a fake context.
        await holder.CommitAsync(cancellationToken);

        // Act
        var combined = await Record.ExceptionAsync(() =>
            ReleaseAndDrainAsync(holder, ended: false, pending, primary));

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(drain)
                .Number);

        var failures = Assert.IsType<AggregateException>(combined)
            .InnerExceptions;

        Assert.Equal(3, failures.Count);
        Assert.Same(primary, failures[0]);
        Assert.IsType<InvalidOperationException>(failures[1]);
        Assert.Same(drain, failures[2]);
        AssertReadersClosed(fixture, host, writer);
    }

    /// <summary>Guards against duplicating the same native waiter failure as a new cleanup cause.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReleaseAndDrainAsync_DrainingTheSameFailedNativeWaiter_KeepsOneOriginatingCause(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.Default, cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(writer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(cancellationToken);
        var pending = writer.Database.ExecuteSqlInterpolatedAsync(

            // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
            // ReSharper disable once StringLiteralAsInterpolationArgument
            $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
            cancellationToken);

        var original = await Record.ExceptionAsync(async () => await pending);

        // Act
        var cleanup = await Record.ExceptionAsync(() =>
            ReleaseAndDrainAsync(holder, ended: false, pending, original));

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(original)
                .Number);

        Assert.Null(cleanup);
        Assert.False(after.InTransaction);
        Assert.True(pending.IsFaulted);
        AssertReadersClosed(fixture, host, writer);
    }
}
