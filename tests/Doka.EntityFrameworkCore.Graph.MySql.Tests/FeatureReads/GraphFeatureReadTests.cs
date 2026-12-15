namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises bounded feature reads under the actual structural session and native owner equality.</summary>
public sealed partial class GraphFeatureReadTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphFeatureReadTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs directly scoped and inherited-owner representations on each selected native server.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    private static GraphReadRequest<FeatureScope, string, string> Request(
        DbContext context
    )
    {
        var host = GraphBinding.Create(context, typeof(FeatureGraph));
        var graph = new GraphReference<FeatureScope>(host.ReferenceDomain, new FeatureScope(1, 7));
        var execution = new GraphExecutionBinding<FeatureScope>(host, graph, null);

        return new GraphReadRequest<FeatureScope, string, string>(execution, true, [], [], [], []);
    }

    private static GraphSourceDescriptor Find(
        GraphReadRequest<FeatureScope, string, string> request,
        Type type
    ) => request.Binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == type);

    private static GraphRoleDescriptor[] Roles(
        GraphSourceDescriptor source,
        params GraphRoleKind[] kinds
    ) => source
        .Roles
        .Where(role => kinds.Contains(role.Kind))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private async Task<NativeDatabase> CreateAsync(
        string target,
        bool scoped,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => GraphFeatureOwnerIndexModel.Configure(model, scoped),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            var start = new DateTime(
                2026,
                1,
                1,
                0,
                0,
                0,
                DateTimeKind.Utc);

            AddInstancesNodesAndWindow(context, start);
            AddRuleEdges(context, start);
            AddOtherInstanceRows(context, start, scoped);

            await context.SaveChangesAsync(cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void AddInstancesNodesAndWindow(
        NativeContext context,
        DateTime start
    )
    {
        context.AddRange(
            new FeatureInstance
            {
                Tenant = 1,
                Graph = 7,
            },
            new FeatureInstance
            {
                Tenant = 1,
                Graph = 8,
            });

        context.AddRange(
            new FeatureNode
            {
                Tenant = 1,
                Graph = 7,
                Id = "Alpha",
            },
            new FeatureNode
            {
                Tenant = 1,
                Graph = 7,
                Id = "Beta",
            },
            new FeatureNode
            {
                Tenant = 1,
                Graph = 8,
                Id = "Alpha",
            },
            new FeatureNode
            {
                Tenant = 1,
                Graph = 8,
                Id = "Beta",
            });

        context.Add(
            new FeatureWindow
            {
                Tenant = 1,
                Graph = 7,
                Owner = "BETA",
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            });
    }

    private static void AddRuleEdges(
        NativeContext context,
        DateTime start
    )
    {
        for (var index = 0; index < 24; index++)
        {
            var id = "edge-" + index.ToString("D2", CultureInfo.InvariantCulture);
            context.Add(
                new FeatureEdge
                {
                    Tenant = 1,
                    Graph = 7,
                    Id = id,
                    From = "ALPHA",
                    To = "beta",
                });

            context.Add(
                new FeatureRule
                {
                    Tenant = 1,
                    Graph = 7,
                    Owner = id.ToUpperInvariant(),
                    Id = 100 + index,
                    FromUtc = start,
                    UntilUtc = start.AddHours(1),
                });

            context.Add(
                new FeatureExclusion
                {
                    Tenant = 1,
                    Graph = 7,
                    Rule = 100 + index,
                    FromUtc = start.AddMinutes(10),
                    UntilUtc = start.AddMinutes(20),
                });
        }
    }

    private static void AddOtherInstanceRows(
        NativeContext context,
        DateTime start,
        bool scoped
    )
    {
        context.Add(
            new FeatureEdge
            {
                Tenant = 1,
                Graph = 8,
                Id = scoped
                    ? "edge-00"
                    : "outside",
                From = "ALPHA",
                To = "beta",
            });

        context.Add(
            new FeatureRule
            {
                Tenant = 1,
                Graph = 8,
                Owner = scoped
                    ? "EDGE-00"
                    : "outside",
                Id = scoped
                    ? 100
                    : 500,
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            });

        context.Add(
            new FeatureExclusion
            {
                Tenant = 1,
                Graph = 8,
                Rule = scoped
                    ? 100
                    : 500,
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            });
    }
}
