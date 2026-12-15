namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the same exact set projection through genuine MySQL and MariaDB maintenance.</summary>
public sealed partial class GraphSetPopulationTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphSetPopulationTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Retains both corruption directions on every selected joint native profile.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, true);
                cases.Add(target.Alias, false);
            }

            return cases;
        }
    }

    /// <summary>Proves the actual scale model selects the shared set owner without native data or IO.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public void TryCreate_ActualScaleMapping_SelectsTheSetPopulationOwner(
        string target
    )
    {
        // Arrange
        var profile = MariaDbTarget
            .Selected()
            .Single(item => item.Alias == target);

        var options = new DbContextOptionsBuilder<NativeContext>().UseMySql(
            "Server=127.0.0.1;Database=population_metadata;User ID=graph;Password=unused",
            profile.NativeVersion,
            provider => provider.UseGraphs());

        using var services = NativeServiceProviderOwner.Build(
            options.Options,
            static registrations => registrations.Replace(
                ServiceDescriptor.Singleton<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()));

        options.UseInternalServiceProvider(services);
        using var host = new NativeContext(options.Options)
        {
            Configuration = Configure,
            EngineVersion = profile.ServerVersion,
        };

        var descriptor = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Binding
            .Descriptor;

        var facts = DescriptorFacts(target, descriptor, host);

        // Act
        var selected = GraphAdjacencySetPopulation.TryCreate(
            descriptor,
            host.GetService<ISqlGenerationHelper>(),
            currentRead: true);

        var ownerProof = selected?.ExactSql(GraphAdjacencyTableRole.MultiOwner, "@scope", "@generation");
        var arcProof = selected?.ExactSql(GraphAdjacencyTableRole.MultiArc, "@scope", "@generation");
        var diagnostic = JsonSerializer.Serialize(facts);
        _output.WriteLine("GRAPH_POPULATION_QUALIFIER " + diagnostic);

        // Assert
        Assert.True(selected is not null, diagnostic);

        foreach (var proof in new[] { Assert.IsType<string>(ownerProof), Assert.IsType<string>(arcProof) })
        {
            // WHY: The 100k PostgreSQL regression exposed anti-join materialization after a fresh
            // bulk population. Keep the nonflattenable native-key proof and reverse coverage check.
            Assert.Contains("WHERE (SELECT COUNT(*) FROM ", proof, StringComparison.Ordinal);
            Assert.Contains(") <> 1", proof, StringComparison.Ordinal);
            Assert.Contains(" OR EXISTS (SELECT 1 FROM ", proof, StringComparison.Ordinal);
            Assert.Contains("`dg_expected`.`L0` = `dg_stored`.`L0`", proof, StringComparison.Ordinal);
        }
    }

    private static object DescriptorFacts(
        string target,
        GraphModelDescriptor descriptor,
        NativeContext host
    )
    {
        return new
        {
            target,
            descriptor.Kind,
            descriptor.IsMultigraph,
            SourceCount = descriptor.Sources.Count,
            PrivateInstance = descriptor.PrivateInstanceProofs is not null,
            HostProofCount = descriptor.HostReadProofs.Count,
            Sources = descriptor
                .Sources
                .Select(source => new
                {
                    source.Path,
                    source.Kind,
                    Roles = source
                        .Roles
                        .Select(role => role.Kind)
                        .ToArray(),
                    PrivateProof = source.PrivateProofs is not null,
                    BaseType = source.Metadata.BaseType?.Name,
                    Discriminator = source.Metadata.FindDiscriminatorProperty()
                        ?.Name,
                    Filters = source.Metadata.GetDeclaredQueryFilters()
                        .Count,
                    Presence = GraphModelFactSelection.ImplicitPresenceProperties(source.Metadata)
                        .Count,
                    GraphKey = Key(source.GraphKey),
                    Key = Key(source.Key),
                    From = Key(source.SourceKey),
                    To = Key(source.TargetKey),
                    PhysicalKey = source
                        .Metadata
                        .FindPrimaryKey()
                        ?.Properties
                        .Select(property => property.Name)
                        .ToArray(),
                })
                .ToArray(),
            Originals = descriptor.Adjacency!
                .Originals
                .Select(original => new
                {
                    original.Slot,
                    original.SourcePaths,
                })
                .ToArray(),
            Endpoints = descriptor
                .Adjacency
                .Endpoints
                .Select(endpoint => new
                {
                    endpoint.NodeSourcePath,
                    endpoint.Side,
                    SelectedKind = endpoint.SelectedKind?.Value?.ToString(),
                    Key = Key(endpoint.CanonicalKey),
                })
                .ToArray(),
            Roles = descriptor
                .Adjacency
                .Tables
                .Select(table => new
                {
                    table.Role,
                    Columns = host.Model.FindEntityType(table.EntityName)!
                        .GetProperties()
                        .Select(property => new
                        {
                            property.Name,
                            property.IsNullable,
                        })
                        .ToArray(),
                })
                .ToArray(),
        };
    }

    private static object? Key(
        GraphKeyDescriptor? key
    ) => key is null
        ? null
        : new
        {
            Type = key.CanonicalType.FullName,
            key.BindingKind,
            Components = key
                .Components
                .Select(component => new
                {
                    component.Path,
                    Literal = component.Literal is not null,
                })
                .ToArray(),
            Properties = key
                .Properties
                .Select(property => new
                {
                    property.Name,
                    property.Metadata.IsNullable,
                    Converter = property
                        .Metadata
                        .GetRelationalTypeMapping()
                        .Converter
                        ?.GetType()
                        .FullName,
                })
                .ToArray(),
        };

    /// <summary>Falls back to the precise inspector on corruption and rebuilds complete native witnesses.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RepairAsync_SetPopulation_DetectsAndRepairsMissingOrWrongEndpointRows(
        string target,
        bool missing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await GraphPopulationRegressionScenario.PrepareAsync(host, cancellationToken);
        await GraphPopulationRegressionScenario.CorruptAsync(host, missing, cancellationToken);

        // Act
        var result = await GraphPopulationRegressionScenario.RepairAsync(host, cancellationToken);

        // Assert
        Assert.False(result.BeforeValid);
        Assert.True(result.AfterValid);
        Assert.Equal(2, result.Hops);
        Assert.Equal(2L, result.Originals);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void Configure(
        ModelBuilder model
    ) => Configure(model, true);

    private static void Configure(
        ModelBuilder model,
        bool adjacency
    )
    {
        GraphScalabilityWorkload.Configure(model, adjacency);
        model
            .Entity<GraphScaleInstance>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphScaleNode>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphScaleEdge>()
            .UseStorageEngine("InnoDB");
    }

    /// <summary>Retains the native EF root predicate when an unmapped discriminator row physically exists.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ValidateAsync_IncompleteRootDiscriminator_CannotAdmitAnUnmappedPhysicalEndpoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<GraphScaleNode>()
                    .HasDiscriminator<string>("NodeKind")
                    .HasValue<GraphScaleNode>("included")
                    .IsComplete(false);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await GraphPopulationRegressionScenario.PrepareIncompleteRootAsync(host, cancellationToken);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        var participating = await host
            .Set<GraphScaleNode>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Contains(report.Findings, finding => finding.Code is GraphValidationCode.ReferenceIntegrity);
        Assert.Equal(2L, participating);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
