namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Consumes new addresses only under the previously captured mapped ordinary header.</summary>
    [Theory]
    [MemberData(nameof(CapturedParticipationCases))]
    public async Task ObserveParticipationAsync_CapturedParticipation_UsesOrdinaryHeaderAndPreservesOwnedAccounting(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await SeedParticipationAsync(database, mode is "large", cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var owner = proof.OwnerSource ?? throw new InvalidOperationException("The selected Host owner is absent.");
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
            cancellationToken);

        var captured = protection.Witnesses[0];
        var selected = mode is "large"
            ? new MySqlGraphHostDomainProtection.SourceAddress[70]
            :
            [
                new MySqlGraphHostDomainProtection.SourceAddress(node, [11L]),
                new MySqlGraphHostDomainProtection.SourceAddress(node, [21L]),
                new MySqlGraphHostDomainProtection.SourceAddress(node, [999L]),
                new MySqlGraphHostDomainProtection.SourceAddress(owner, [7L]),
            ];

        if (mode is "large")
        {
            for (var index = 0; index < selected.Length; index++)
            {
                selected[index] = new MySqlGraphHostDomainProtection.SourceAddress(node, [1000L + index]);
            }
        }

        using var canceled = new CancellationTokenSource();

        if (mode is "cancel")
        {
            await canceled.CancelAsync();
        }

        if (mode is "anchor-change")
        {
            await using var change = scope.Lease.NativeConnection.CreateCommand();
            change.Transaction = Assert.IsType<MySqlTransaction>(scope.Lease.NativeTransaction);
            change.CommandText = "UPDATE `HostProofOwners` SET `Revision` = 1 WHERE `Id` = 7";
            boundary.RecordPossibleEffect();
            await change.ExecuteNonQueryAsync(cancellationToken);
        }

        var before = execution.RetainedRecords;
        MySqlGraphHostDomainProtection.ParticipationPage? page = null;
        bool[]? values = null;
        Exception? disposed = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            page = await protection.ObserveParticipationAsync(
                captured,
                selected,
                mode is "cancel"
                    ? canceled.Token
                    : cancellationToken);
        });

        if (page is not null)
        {
            values = new bool[page.Count];

            for (var index = 0; index < values.Length; index++)
            {
                values[index] = page.Participates(index);
            }

            page.Dispose();
            disposed = Record.Exception(() => page.Participates(0));
        }

        var after = execution.RetainedRecords;
        var snapshot = captured.SnapshotVersion;

        // WHY: Release protection before the following parent proof/frame finalization (await
        // scope.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("End participation-only control."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before Assert.Equal(before, after); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.Equal(before, after);
        Assert.Equal(0L, snapshot);

        if (mode is "anchor-change")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Null(page);
            Assert.Null(values);
        }
        else if (mode is "cancel")
        {
            Assert.Equal(
                canceled.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);

            Assert.Null(page);
            Assert.Null(values);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(values);
            Assert.IsType<ObjectDisposedException>(disposed);

            if (mode is "large")
            {
                Assert.Equal(70, values.Length);

                for (var index = 0; index < values.Length; index++)
                {
                    Assert.Equal(index % 2 == 0, values[index]);
                }
            }
            else
            {
                Assert.Equal(s_expectedBoolTrueFalseFalseTrue, values);
            }
        }

        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects a different captured header despite equal values or shared Host entity metadata.</summary>
    [Theory]
    [MemberData(nameof(ParticipationOwnershipCases))]
    public async Task ObserveParticipationAsync_CapturedParticipation_RequiresOriginalProtectionSourceAndLivePage(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var other = GraphBinding.Create(context, typeof(OtherHostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var node = (mode is "foreign-source"
            ? other
            : binding).Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var first = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
            cancellationToken);

        using var second = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
            cancellationToken);

        var captured = mode is "foreign-witness"
            ? second.Witnesses[0]
            : first.Witnesses[0];

        MySqlGraphHostDomainProtection.ParticipationPage? page = null;
        Exception? released = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            page = await first.ObserveParticipationAsync(
                captured,
                [new MySqlGraphHostDomainProtection.SourceAddress(node, [11L])],
                cancellationToken);
        });

        // WHY: The Act phase deliberately closes first before if (page is not null) and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        if (page is not null)
        {
            // WHY: The released page is intentionally accessed to verify that its ownership witness rejects reuse.
            // ReSharper disable once AccessToDisposedClosure
            released = Record.Exception(() => page.Participates(0));
            page.Dispose();
        }

        // WHY: Release second before the following parent proof/frame finalization (await scope.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("End captured ownership control."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before if (mode is "released") and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        if (mode is "released")
        {
            Assert.Null(failure);
            Assert.NotNull(page);
            Assert.IsType<ObjectDisposedException>(released);
        }
        else
        {
            Assert.IsType<ArgumentException>(failure);
            Assert.Null(page);
        }

        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
