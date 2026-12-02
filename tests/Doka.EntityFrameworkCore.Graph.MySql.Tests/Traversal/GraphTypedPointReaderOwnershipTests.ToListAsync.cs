namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    /// <summary>Records ordinary EF cleanup when its Host cancels in the actual executed-reader callback.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToListAsync_OrdinaryEfCancellation_ControlRecordsActualReturnedReaderCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        var fault = new OrdinaryCancellationFault(operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // WHY: A captured locator keeps the parameterized query shape used by this reader-ownership control.
        // ReSharper disable once ConvertToConstant.Local
        var locator = 1L;

        List<long>? observed = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            observed = await context
                .Set<TypedReaderLongEdge>()
                .Where(value => value.Storage == locator)
                .Select(value => value.Id)
                .ToListAsync(operation.Token);
        });

        var nativeClosed = fault.NativeReader?.IsClosed;
        var hostDisposals = fault.Reader?.DisposeCount;
        var registrations = database.Probe.OpenReaders;

        if (fault is { NativeReader.IsClosed: false, Reader: { } abandoned })
        {
            // WHY: Preserve the failed control's real leak observation before isolated fixture cleanup.
            await abandoned.DisposeAsync();
        }

        var live = await ScalarAsync(context, cancellationToken);
        _output.WriteLine(
            "Ordinary EF control: native closed="
            + nativeClosed
            + "; Host disposals="
            + hostDisposals
            + "; EF close callback="
            + (fault.ClosingReader is not null)
            + "; EF dispose callback="
            + (fault.DisposingReader is not null)
            + "; EF probe registrations="
            + registrations.ToString(CultureInfo.InvariantCulture));

        // Assert
        Assert.True(operation.IsCancellationRequested);
        Assert.Equal(1, fault.ExecutedCount);

        if (failure is null)
        {
            Assert.Equal(s_expectedLong11L, observed);
        }
        else
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);

            Assert.Null(observed);
        }

        Assert.True(nativeClosed);
        Assert.Equal(1, hostDisposals);
        Assert.Equal(1, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);

        if (fault.ClosingReader is { } closing)
        {
            Assert.Same(fault.Reader, closing);
        }

        if (fault.DisposingReader is { } disposing)
        {
            Assert.Same(fault.Reader, disposing);
        }
    }
}
