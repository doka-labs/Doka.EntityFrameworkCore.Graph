namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryParticipationTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Uses one authentic source read whose child and parent each retain their own explicit proof.</summary>
    [Theory]
    [MemberData(nameof(HeaderUnionCases))]
    public async Task ProtectAsync_SeparateExplicitChildAndParentHeaders_FormOneAuthenticOrdinaryUnion(
        string target,
        bool closeParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownGraphScope: false, separateProofs: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Window);
        var address = new MySqlGraphHostDomainProtection.SourceAddress(source, [101L]);
        var child = binding.Descriptor.HostReadProofs.Single(proof => proof.Name is "child");
        var parent = binding.Descriptor.HostReadProofs.Single(proof => proof.Name is "parent");
        List<MySqlGraphHostDomainProtection.DomainRequest> requests =
        [
            new(binding, child, GraphInstanceKey.Of(7L), [address]),
        ];

        if (closeParent)
        {
            requests.Add(
                new MySqlGraphHostDomainProtection.DomainRequest(binding, parent, GraphInstanceKey.Of(7L), []));
        }

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        var membership = false;
        var headerCount = 0;
        var names = Array.Empty<string>();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await guard.ProtectAsync(requests, cancellationToken);
            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                7L,
                [source],
                guard,
                cancellationToken);

            var read = await guard.OpenSourceReadAsync(maintenance.Protection, source, cancellationToken);
            using var page = await guard.ObserveSourceBeforeAsync(read, [address], cancellationToken);
            membership = page.Participates(0);
            headerCount = read.Observations.Count;
            names = read
                .Observations
                .Select(observation => observation.Request.Proof.Name)
                .Order()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            // WHY: Release page before the following parent proof/frame finalization (guard.SealSourceBefore(););
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            page.Dispose();
            guard.SealSourceBefore();
            await guard.VerifyUnchangedAsync(cancellationToken);
            await frame.CompleteAsync(cancellationToken);
            guard.Complete(frame);
        });

        if (failure is not null)
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // WHY: The Act phase deliberately closes guard and frame before Assert.Single(child.SourcePaths); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Single(child.SourcePaths);
        Assert.Single(parent.SourcePaths);
        Assert.DoesNotContain(source.Path, parent.SourcePaths);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (closeParent)
        {
            Assert.Null(failure);
            Assert.True(membership);
            Assert.Equal(2, headerCount);
            Assert.Equal(s_expectedStringChildParent, names);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.False(membership);
            Assert.Equal(0, headerCount);
        }
    }
}
