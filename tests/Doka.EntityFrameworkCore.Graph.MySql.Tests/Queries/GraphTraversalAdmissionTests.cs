namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTraversalAdmissionTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphTraversalAdmissionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string> PathAdmissionCases
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "node-reference");
                data.Add(target.Alias, "node-data");
                data.Add(target.Alias, "edge-reference");
                data.Add(target.Alias, "edge-data");
            }

            return data;
        }
    }

    public static TheoryData<string, string, GraphReferenceRole> MissingOperandCases
    {
        get
        {
            var data = new TheoryData<string, string, GraphReferenceRole>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "source", GraphReferenceRole.Node);
                data.Add(target.Alias, "target", GraphReferenceRole.Node);
                data.Add(target.Alias, "both", GraphReferenceRole.Node);
                data.Add(target.Alias, "graph", GraphReferenceRole.Graph);
            }

            return data;
        }
    }

    public static TheoryData<string, string> RejectedStartCases
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "contains");
                data.Add(target.Alias, "reachability");
                data.Add(target.Alias, "shortest");
            }

            return data;
        }
    }

    public static TheoryData<string, string> UntranslatedMethodCases
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "node");
                data.Add(target.Alias, "edge");
            }

            return data;
        }
    }

    private sealed class UntranslatedPredicateCounter
    {
        private int _calls;

        internal int Calls => Volatile.Read(ref _calls);

        internal bool Accept(
            long value
        )
        {
            Interlocked.Increment(ref _calls);

            return value > 0;
        }
    }
}
