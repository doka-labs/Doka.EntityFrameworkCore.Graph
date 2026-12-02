namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    private static readonly bool[] s_expectedBoolTrueTrueFalseFalse = [true, true, false, false];
    private static readonly bool[] s_expectedBoolTrueTrueFalseTrue = [true, true, false, true];
    private static readonly string[] s_expectedString0001008000Ff = ["00", "0100", "8000", "FF"];
    private readonly GraphDatabaseFixture _fixture;

    public GraphSetQueryIntegrationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    public static TheoryData<string, bool> CacheTargets
    {
        get
        {
            var targets = new TheoryData<string, bool>();
            var selected = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                var target = selected[index];
                targets.Add(target.Alias, false);
                targets.Add(target.Alias, true);
            }

            return targets;
        }
    }

    private static Action<ModelBuilder> CacheModel(
        bool installed
    ) => model =>
    {
        NativeGraphDefinitions.ConfigureScalar(model);

        if (installed)
        {
            model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("CacheSet"));
        }
    };

    private static NativeContext CacheContext(
        NativeDatabase database,
        Action<ModelBuilder> configure
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, pooling: false, reset: true);

        // WHY: This same-context test requires a controlled default query-cache lifetime. A shared
        // bounded cache can evict entries while unrelated model fixtures execute concurrently.
        // Only cross-context service-provider reuse is disabled; compiled-query caching stays enabled.
        options.EnableServiceProviderCaching(false);
        var context = new NativeContext(options.Options)
        {
            Configuration = configure,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static GraphQuery<long> CacheQuery(
        NativeContext context
    )
    {
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        return scope
            .Nodes
            .WhereExists(scope.ReachableFrom(1), (node, reached) => node.Key == reached.Key)
            .Select(node => node.Key)
            .OrderBy(key => key);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasGraph : GraphAccess<string, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasInstance
    {
        public string Id { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasNode
    {
        public long Id { get; set; }
        public string GraphId { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryOutputGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryOutputNode
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public byte[] Bytes { get; set; } = [];
    }
}
