namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Native baseline address batches cannot outlive or substitute their genuine producing page.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task ObserveSourceBeforeAsync_NativeBaselineAddresses_RejectDisposedAndOtherGenuinePages(
        string target,
        bool otherPage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(
            [
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    Assert.Single(binding.Descriptor.HostReadProofs),
                    GraphInstanceKey.Of(7L),
                    []),
            ],
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            guard,
            cancellationToken);

        using var current = scope.OpenSource(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine native address page is absent.");

        var first = MySqlGraphHostDomainProtection.SourceAddress.FromNative(frame, binding, page.NativePage, 0);
        List<MySqlGraphHostDomainProtection.SourceAddress> addresses = [first];
        using var next = otherPage
            ? scope.OpenSource(source)
            : null;

        using var second = next is null
            ? null
            : await next.ReadAsync(1, cancellationToken);

        if (otherPage)
        {
            Assert.NotNull(second);
            addresses.Add(
                MySqlGraphHostDomainProtection.SourceAddress.FromNative(frame, binding, second.NativePage, 0));
        }
        else
        {
            // WHY: Page is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            page.Dispose();
        }

        var read = await guard.OpenSourceReadAsync(scope.Protection, source, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var before = await guard.ObserveSourceBeforeAsync(read, addresses, cancellationToken);
        });

        // WHY: Release second and next before the following parent proof/frame finalization (page.Dispose(););
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second?.Dispose();

        // WHY: The next page is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        next?.Dispose();

        // WHY: Page is explicitly released at the selected test transition and again on the final cleanup/idempotence
        // path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Release current, scope and guard before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The scope is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        // WHY: The guard is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native input was not rejected."),
            CancellationToken.None);

        // Assert
        if (otherPage)
        {
            Assert.IsType<GraphMutationRejectedException>(failure);
        }
        else
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Parameters.Any(parameter
                => parameter.Name.Contains("source_address_", StringComparison.Ordinal)));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
