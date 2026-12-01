namespace Doka.Graph.Providers.Tests;

/// <summary>
/// Checks direct mutations, bulk sources, generated references and atomic groups through public APIs.
/// </summary>
public sealed partial class ProviderMutationTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderMutationTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets complete, finite asynchronous and native EF projection input variants for each target.</summary>
    public static TheoryData<string, int> Sources
    {
        get
        {
            var data = new TheoryData<string, int>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source);
                }
            }

            return data;
        }
    }

    private static async IAsyncEnumerable<NamedEdgeInput<long, long>> FailingSource(
        Exception original,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        yield return new NamedEdgeInput<long, long>(101, new EdgeInput<long>(1, 2));
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();

        throw original;
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IReadOnlyList<T> values,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: Read the indexed input in order while preserving each pending yield and cancellation check.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Count; index++)
        {
            // WHY: A genuinely pending MoveNextAsync exercises asynchronous source ownership.
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            yield return values[index];
        }
    }

    private sealed record CreatedProjection(
        string Correlation,
        long Key
    );
}
