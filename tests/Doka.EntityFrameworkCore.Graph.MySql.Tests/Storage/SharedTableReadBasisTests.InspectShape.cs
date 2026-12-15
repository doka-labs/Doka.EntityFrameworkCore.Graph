namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Independent predicate roots require their own complete actual protected union.</summary>
    [Theory]
    [MemberData(nameof(DependencyCases))]
    public async Task InspectShape_IndependentSourcePredicates_ConsumeTheActualDeclaredUnion(
        string target,
        string coverage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            false,
            false,
            true,
            cancellationToken,
            dependencies: true,
            coverDependency: coverage is not "missing-union");

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (coverage is "stale")
        {
            _ = await context
                .Set<Owner>()
                .Select(row => row.Version)
                .ToListAsync(cancellationToken);

            await using var writer = database.CreateContext();
            await writer.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                writer,
                "UPDATE `SharedOwners` SET `Version`='changed-before-protection' WHERE `Id`=7",
                cancellationToken);
        }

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

        List<long> ids = [];
        using var guard = new MySqlGraphNativeProofGuard(frame);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            _ = MySqlGraphWriterSourceQuery.InspectShape(binding, source);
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
            using var page = await current.ReadAsync(8, cancellationToken)
                ?? throw new InvalidOperationException("The covered dependency source is absent.");

            for (var index = 0; index < page.Count; index++)
            {
                ids.Add((long)page.Root.Value(page[index], source.Metadata.FindProperty(nameof(Detail.Id))!)!);
            }
        });

        if (failure is null)
        {
            await CompleteGuardAsync(frame, guard, cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes guard before if (coverage is "complete") and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // Assert
        AssertCoverageOutcome(coverage, failure, ids);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void AssertCoverageOutcome(
        string coverage,
        Exception? failure,
        List<long> ids
    )
    {
        if (coverage is "complete")
        {
            Assert.Null(failure);
            Assert.Equal([11L, 13L], ids.Order());
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Empty(ids);
        }
    }
}
