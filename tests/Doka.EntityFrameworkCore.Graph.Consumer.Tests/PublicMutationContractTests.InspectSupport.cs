namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Inspection does not enumerate input and a failing enumerator is consumed once and disposed.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InspectSupport_FiniteSourceFailure_PreservesOriginalExceptionAndDisposesOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var expected = new InvalidOperationException("consumer-source-failure");
        var enumerations = 0;
        var disposals = 0;

        IEnumerable<EdgeInput<long>> Input()
        {
            enumerations++;

            try
            {
                yield return new EdgeInput<long>(1, 2);

                throw expected;
            }
            finally
            {
                disposals++;
            }
        }

        var operation = Writer(host)
            .CreateEdges(Input());

        // Act
        operation.InspectSupport();
        var before = enumerations;
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, before);
        Assert.Same(expected, failure);
        Assert.Equal(1, enumerations);
        Assert.Equal(1, disposals);
        Assert.Equal(0, stored);
    }
}
