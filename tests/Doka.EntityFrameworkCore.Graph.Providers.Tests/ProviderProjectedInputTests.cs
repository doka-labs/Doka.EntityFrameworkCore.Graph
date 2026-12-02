namespace Doka.Graph.Providers.Tests;

/// <summary>Preserves logical input fields when EF shares repeated native projection values.</summary>
public sealed class ProviderProjectedInputTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderProjectedInputTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets repeated physical-column and repeated constant input variants for each native target.</summary>
    public static TheoryData<string, bool> Inputs
    {
        get
        {
            var data = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                // WHY: Every variant supplies edge keys; the shared SQL Server edge key is IDENTITY, whose rejection
                // ProviderSuppliedIdentityTests covers.
                if (target.IsSqlServer)
                {
                    continue;
                }

                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    /// <summary>Copies each logical endpoint even when both are bound to the same SQL projection ordinal.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Inputs))]
    public async Task ExecuteAsync_RepeatedColumnsAndConstants_PreserveEveryProjectedInputField(
        string target,
        bool constants
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var inputs = constants
            ? host
                .Inputs
                .OrderBy(row => row.Id)
                .Select(row => new NamedEdgeInput<long, long>(
                    row.EdgeId,
                    new EdgeInput<long>(1L, 1L)))
            : host
                .Inputs
                .OrderBy(row => row.Id)
                .Select(row => new NamedEdgeInput<long, long>(
                    row.EdgeId,
                    new EdgeInput<long>(row.Source, row.Source)));

        var expected = constants
            ? 1L
            : 5L;

        var operation = ProviderSeed
            .Writer(host)
            .AddNamedEdgesFrom(inputs);

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(2, 0), receipt);
        Assert.Equal(new long[] { 101, 102 }, stored.Select(row => row.Id));
        Assert.All(
            stored,
            row =>
            {
                Assert.Equal(expected, row.Source);
                Assert.Equal(expected, row.Target);
            });

        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
