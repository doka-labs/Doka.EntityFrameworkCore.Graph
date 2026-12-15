namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises persisted public mutation contracts from an assembly without friend access.</summary>
public sealed partial class PublicMutationContractTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicMutationContractTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each configured native target and independently reported source contract.</summary>
    public static TheoryData<string, int> Sources
    {
        get
        {
            var result = new TheoryData<string, int>();

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var kind = 0; kind < 3; kind++)
                {
                    result.Add(target.Alias, kind);
                }
            }

            return result;
        }
    }

    /// <summary>Gets the configured real native server targets.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                result.Add(target.Alias);
            }

            return result;
        }
    }

    private static GraphMutationWriter<long, long, Guid> Writer(
        PublicContractContext host
    ) => host
        .Graph<PublicContractGraph>()
        .InGraph(7L)
        .Structural()
        .Mutations();

    private static async Task SeedAsync(
        PublicContractContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host
            .Graph<PublicContractGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Nodes.AddRange(new ContractNode { Id = 1 }, new ContractNode { Id = 2 }, new ContractNode { Id = 3 });
        host.Inputs.AddRange(
            new ContractInput
            {
                Id = 1,
                Key = Guid.NewGuid(),
                Source = 1,
                Target = 2,
                Label = "first",
                Weight = 11,
                Correlation = "input-first",
            },
            new ContractInput
            {
                Id = 2,
                Key = Guid.NewGuid(),
                Source = 1,
                Target = 2,
                Label = "second",
                Weight = 22,
                Correlation = "input-second",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await host
            .Graph<PublicContractGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IEnumerable<T> rows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return row;
        }

        await Task.CompletedTask;
    }

    private sealed record CreatedProjection(
        string Correlation,
        Guid Key
    );
}
