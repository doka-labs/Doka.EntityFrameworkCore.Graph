namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    private static readonly string[] s_expectedStringBetaBetaZ = ["beta", "Beta", "z"];
    private static readonly string[] s_expectedStringAlphaAlpha = ["alpha", "ALPHA"];
    private static readonly string[] s_expectedStringZBetaBeta = ["z", "beta", "Beta"];
    private static readonly string[] s_expectedStringAb = ["a", "b"];
    private readonly GraphDatabaseFixture _fixture;

    public GraphPagingIntegrationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    private static Type NativeFactoryType => new ServiceCollection()
        .AddEntityFrameworkDokaMySql()
        .Single(descriptor => descriptor.ServiceType == typeof(IQueryTranslationPostprocessorFactory))
        .ImplementationType!;

    private static Type NativeCompilationFactoryType => new ServiceCollection()
        .AddEntityFrameworkDokaMySql()
        .Single(descriptor => descriptor.ServiceType == typeof(IQueryCompilationContextFactory))
        .ImplementationType!;

    public static IEnumerable<TheoryDataRow<string, int>> ReplacementCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once LoopCanBeConvertedToQuery
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var replacement in new[]
                {
                    0,
                    1,
                    2,
                    3,
                    4,
                })
            {
                yield return new TheoryDataRow<string, int>(target.Alias, replacement);
            }
        }
    }

    public static IEnumerable<TheoryDataRow<string, bool>> OpaqueCompilationCases()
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

    /// <summary>Checks both genuine Host replacement forms while sharing equivalent singleton services.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> EquivalentReplacementCases()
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

    private static void ConfigureBinaryOrder(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureJoined(model);
        model
            .Entity<NativeJoinedNode>()
            .Property<byte[]>("SortBytes")
            .HasColumnType("varbinary(16)");
    }

    private static DbContextOptions<NativeContext> ReplacementOptions(
        NativeDatabase database,
        int replacement
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();

        // WHY: Keep fixture scaffolding first in EF's order-sensitive replacement dictionary.
        // The Host factory still changes before or after UseGraphs as the case requires.
        options.ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();

        if (replacement is 1 or 3)
        {
            ReplaceFactory(options, replacement == 3);
        }

        database.ConfigureAutomaticOptions(options, false, true);

        if (replacement is 2 or 4)
        {
            ReplaceFactory(options, replacement == 4);
        }

        return options.Options;
    }

    private static void ReplaceFactory(
        DbContextOptionsBuilder options,
        bool specific
    )
    {
        var method = typeof(DbContextOptionsBuilder)
            .GetMethods()
            .Single(candidate => candidate.Name == nameof(DbContextOptionsBuilder.ReplaceService)
                && candidate.GetGenericArguments()
                    .Length
                == (specific
                    ? 3
                    : 2));

        Type[] arguments = specific
            ?
            [
                typeof(IQueryTranslationPostprocessorFactory),
                NativeFactoryType, typeof(WitnessFactory),
            ]
            :
            [
                typeof(IQueryTranslationPostprocessorFactory),
                typeof(WitnessFactory),
            ];

        method
            .MakeGenericMethod(arguments)
            .Invoke(options, []);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedPagingGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OpaqueCompilationFactory : IQueryCompilationContextFactory
    {
        private readonly IQueryCompilationContextFactory _inner;

        public OpaqueCompilationFactory(
            IServiceProvider services
        )
        {
            _inner = (IQueryCompilationContextFactory)ActivatorUtilities.CreateInstance(
                services,
                NativeCompilationFactoryType);
        }

        public QueryCompilationContext Create(
            bool async
        )
        {
            var context = _inner.Create(async);
            context.Tags.Add("host-opaque-compilation-witness");

            return context;
        }
    }

    private sealed class WitnessFactory : IQueryTranslationPostprocessorFactory
    {
        private readonly IServiceProvider _services;

        public WitnessFactory(
            IServiceProvider services
        )
        {
            _services = services;
        }

        public QueryTranslationPostprocessor Create(
            QueryCompilationContext context
        )
        {
            context.Tags.Add("host-factory-witness");
            var native =
                (IQueryTranslationPostprocessorFactory)ActivatorUtilities.CreateInstance(_services, NativeFactoryType);

            return native.Create(context);
        }
    }
}
