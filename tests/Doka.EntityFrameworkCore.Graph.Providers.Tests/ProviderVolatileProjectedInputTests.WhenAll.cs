namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVolatileProjectedInputTests
{
    /// <summary>Isolates native compiler publications for concurrent independent Host contexts.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task WhenAll_IndependentContexts_KeepTheirVolatileInputCaptureIsolated(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var secondDatabase = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var first = firstDatabase.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await using var second = secondDatabase.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(first, cancellationToken);
        await PrepareAsync(second, cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var observations = await Task.WhenAll(
            CaptureAsync(first, cancellationToken),
            CaptureAsync(second, cancellationToken));

        // Assert
        Assert.All(
            observations,
            rows =>
            {
                Assert.Equal(InputCount, rows.Count);
                Assert.All(rows, row => Assert.Equal(row.FirstSample, row.SameSample));
            });

        Assert.Same(firstTransaction, first.Database.CurrentTransaction);
        Assert.Same(secondTransaction, second.Database.CurrentTransaction);
    }
}
