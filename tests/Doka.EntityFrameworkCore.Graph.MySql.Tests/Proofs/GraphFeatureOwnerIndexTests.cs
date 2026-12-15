namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies automatic owner paths on real Unicode tables with repeated cross-domain owners.</summary>
public sealed class GraphFeatureOwnerIndexTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphFeatureOwnerIndexTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Runs the same actual schema with directly mapped or owner-derived graph coordinates.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false);
                result.Add(targets[index].Alias, true);
            }

            return result;
        }
    }

    /// <summary>Preserves multiple native owner matches and qualifies every installed auxiliary prefix.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task FindEntityType_AutomaticOwnerIndexes_QualifyWithoutSyntheticScopeOrGlobalUniqueness(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => GraphFeatureOwnerIndexModel.Configure(model, scoped),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        AddCrossDomainOwnerRows(context);
        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(FeatureGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        var definitions = OwnerIndexDefinitions(scoped);
        List<string> qualified = [];

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            foreach (var definitionValue in definitions)
            {
                var (type, names) = definitionValue;
                var entity = context.Model.FindEntityType(type)!;
                var table = new MySqlGraphMutationTable(entity, context.GetService<ISqlGenerationHelper>());
                var prefix = names
                    .Select(name => entity.FindProperty(name)!)
                    .ToArray();

                qualified.Add(
                    await MySqlGraphNativeIndexQualification.QualifyIndexAsync(
                        frame,
                        table,
                        prefix,
                        cancellationToken));
            }
        });

        var matches = await context
            .Set<FeatureNode>()
            .CountAsync(row => row.Id == "ALPHA", cancellationToken);

        var rules = await context
            .Set<FeatureRule>()
            .CountAsync(row => row.Id == 101, cancellationToken);

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.Equal(definitions.Length, qualified.Count);
        Assert.All(qualified, name => Assert.False(string.IsNullOrEmpty(name)));
        Assert.Equal(2, matches);
        Assert.Equal(2, rules);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.DoesNotContain(
            context.Model.FindEntityType(typeof(FeatureRule))!.GetIndexes(),
            index => index is { IsUnique: true, Properties: [{ Name: "Id" }] });
    }

    private static void AddCrossDomainOwnerRows(
        DbContext context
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
                StorageId = 11,
                Tenant = 1,
                Graph = 7,
                Id = "Alpha",
            },
            new FeatureNode
            {
                StorageId = 12,
                Tenant = 1,
                Graph = 7,
                Id = "Beta",
            },
            new FeatureNode
            {
                StorageId = 21,
                Tenant = 1,
                Graph = 8,
                Id = "alpha",
            },
            new FeatureNode
            {
                StorageId = 22,
                Tenant = 1,
                Graph = 8,
                Id = "beta",
            });

        context.AddRange(
            new FeatureEdge
            {
                StorageId = 31,
                Tenant = 1,
                Graph = 7,
                Id = "edge-a",
                From = "ALPHA",
                To = "BETA",
            },
            new FeatureEdge
            {
                StorageId = 32,
                Tenant = 1,
                Graph = 8,
                Id = "edge-b",
                From = "ALPHA",
                To = "BETA",
            });

        AddOwnedAuxiliaryRows(context);
    }

    private static void AddOwnedAuxiliaryRows(
        DbContext context
    )
    {
        var start = new DateTime(
            2026,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        context.AddRange(
            new FeatureRule
            {
                StorageId = 41,
                Tenant = 1,
                Graph = 7,
                Owner = "edge-a",
                Id = 101,
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            },
            new FeatureRule
            {
                StorageId = 42,
                Tenant = 1,
                Graph = 8,
                Owner = "edge-b",
                Id = 101,
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            });

        context.Add(
            new FeatureWindow
            {
                StorageId = 51,
                Tenant = 1,
                Graph = 7,
                Owner = "ALPHA",
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            });

        context.Add(
            new FeatureExclusion
            {
                StorageId = 61,
                Tenant = 1,
                Graph = 7,
                Rule = 101,
                FromUtc = start,
                UntilUtc = start.AddHours(1),
            });

        context.Add(
            new FeatureDuration
            {
                StorageId = 71,
                Tenant = 1,
                Graph = 7,
                Owner = "edge-a",
                FromUtc = start,
                UntilUtc = start.AddHours(1),
                Kind = GraphDurationSectionKind.Constant,
                Duration = TimeSpan.FromMinutes(5),
            });
    }

    private static (Type, string[])[] OwnerIndexDefinitions(
        bool scoped
    )
    {
        return
        [
            (typeof(FeatureNode), ["Id"]),
            (typeof(FeatureEdge), ["Id"]),
            (typeof(FeatureRule), ["Id"]),
            (typeof(FeatureWindow), scoped
                ? ["Tenant", "Graph", "Owner"]
                : ["Owner"]),
            (typeof(FeatureRule), scoped
                ? ["Tenant", "Graph", "Owner"]
                : ["Owner"]),
            (typeof(FeatureExclusion), scoped
                ? ["Tenant", "Graph", "Rule"]
                : ["Rule"]),
            (typeof(FeatureDuration), scoped
                ? ["Tenant", "Graph", "Owner"]
                : ["Owner"]),
        ];
    }
}
