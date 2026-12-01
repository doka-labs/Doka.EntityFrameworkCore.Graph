namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies real existential and native composed-basis consumers on the joint provider.</summary>
public sealed partial class GraphSetCandidateTests
{
    private static readonly int[] s_expectedInt12 = [1, 2];
    private static readonly int[] s_expectedInt01 = [0, 1];
    private static readonly int[] s_expectedInt11 = [1, 1];
    private static readonly string[] s_expectedStringValueValue = ["value  ", "VALUE"];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphSetCandidateTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    public static IEnumerable<TheoryDataRow<string, bool>> Cases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            yield return new TheoryDataRow<string, bool>(target.Alias, false);
            yield return new TheoryDataRow<string, bool>(target.Alias, true);
        }
    }

    public static IEnumerable<TheoryDataRow<string, bool, bool>> IdentityCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            yield return new TheoryDataRow<string, bool, bool>(target.Alias, false, false);
            yield return new TheoryDataRow<string, bool, bool>(target.Alias, true, false);
            yield return new TheoryDataRow<string, bool, bool>(target.Alias, false, true);
            yield return new TheoryDataRow<string, bool, bool>(target.Alias, true, true);
        }
    }

    private static GraphQueryReadContext ReadContext(
        NativeContext host,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        var read = new GraphQueryReadContext(options, cancellationToken);
        read.PageBasisPlatform = new GraphQueryPageBasisPlatform(
            host,
            read.Execution,
            selectedCancellationToken => read.Execution.Checkpoint(selectedCancellationToken),
            static selectedCancellationToken => selectedCancellationToken.ThrowIfCancellationRequested(),
            static (name, select) => $$"""
                CREATE TEMPORARY TABLE {{name}} ENGINE=InnoDB ROW_FORMAT=DYNAMIC AS {{select}}
                """,
            static name => $$"""DROP TEMPORARY TABLE {{name}}""",
            static name => $$"""SELECT COUNT(*) FROM {{name}}""",
            canCopyDirect: static _ => false,

            // WHY: This owner-only control freshly creates ordinary scalar tables with no generated columns.
            canRepeatHostRows: static (_, _) => ValueTask.FromResult(true));

        return read;
    }

    private static GraphScope<long, long, SimpleEdgeKey<long>> Scope(
        NativeContext host,
        bool candidate
    ) => host
        .Graph<NativeDirectedGraph>()
        .InGraph(7)
        .Structural()
        .WithQueryOptions(
            new GraphQueryOptions
            {
                Algorithms = new GraphAlgorithmOptions
                {
                    ExistentialStrategy = candidate
                        ? GraphExistentialStrategy.CommonReverse
                        : GraphExistentialStrategy.PairRelation,
                    ResultBasisStrategy = candidate
                        ? GraphResultBasisStrategy.Shared
                        : GraphResultBasisStrategy.Direct,
                },
            });
}
