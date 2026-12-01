namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeColumnDomainTests
{
    /// <summary>An authentic source scalar loan cannot qualify a private range, or vice versa.</summary>
    [Theory]
    [MemberData(nameof(LoanKinds))]
    public async Task BeginNativeScalarObservation_ProtectedRead_RejectsTheWrongGenuineObservationKindBeforeCatalogIo(
        string target,
        bool privateRead
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var metadata = privateRead
            ? binding.Source.Metadata
            : owner.Metadata;

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var observation = database.Probe.Observe();
        Exception? failure;

        // Act
        using (var loan = privateRead
            ? frame.BeginNativeScalarObservation(cancellationToken)
            : frame.BeginNativeMetadataObservation(range, metadata, cancellationToken))
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var columns = privateRead
                    ? await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                        frame,
                        loan,
                        definition,
                        binding,
                        range,
                        [binding.Address[0]],
                        cancellationToken)
                    : await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                        frame,
                        loan,
                        definition,
                        owner,
                        range.RequireLocator(frame, metadata),
                        [owner.Metadata.FindProperty(nameof(DomainOwner.Code))!],
                        cancellationToken);
            });
        }

        // WHY: Release range before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The wrong loan qualified."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(database.Probe.Commands, command => IsColumns(command.Sql));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Preserves budget and cancellation origin without publishing facts or reading the catalog.</summary>
    [Theory]
    [MemberData(nameof(Limits))]
    public async Task BeginNativeScalarObservation_ProtectedColumnFailure_PreservesBudgetOrCallerCancellationOrigin(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cancel
                    ? 64
                    : 3,
            },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var observation = database.Probe.Observe();
        Exception? failure;

        // Act
        using (var loan = frame.BeginNativeScalarObservation(cancellationToken))
        {
            if (cancel)
            {
                await demand.CancelAsync();
            }

            failure = await Record.ExceptionAsync(async () =>
            {
                using var columns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                    frame,
                    loan,
                    definition,
                    owner,
                    range.RequireLocator(frame, owner.Metadata),
                    [
                        owner.Metadata.FindProperty(nameof(DomainOwner.Text))!,
                        owner.Metadata.FindProperty(nameof(DomainOwner.Number))!,
                    ],
                    demand.Token);
            });
        }

        // WHY: Release range before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The bounded read qualified."),
            cancellationToken);

        // Assert
        if (cancel)
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.True(execution.IsOwnedBudgetFailure(Assert.IsType<GraphBudgetExceededException>(failure)));
        }

        Assert.DoesNotContain(database.Probe.Commands, command => IsColumns(command.Sql));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }
}
