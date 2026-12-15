namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetConventionParityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Executes public recursive answers and the bounded native frontier through real UseModel.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task GenerateModel_Compiled_UseModelPreservesHostRoundTripNativeHeaderAndNumericFrontierContinuation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var ordinary = GraphWorksetConventionTests.CreateContext(database);
        await GraphWorksetConventionTests.SeedAsync(ordinary, cancellationToken);
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var runtime = ordinary.Model;
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(runtime, typeof(GraphWorksetConventionTests.ConventionGraph));
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(GraphWorksetConventionTests.ConventionContext),
            ModelNamespace = "Doka.Graph.NativeConventions.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        using var observation = database.Probe.Observe();

        // Act
        var source = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var compilation = await compiler.CompileAsync(
            source.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var compiledModel =
            (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

        await using var compiled = GraphWorksetConventionTests.CreateContext(database, compiledModel);
        await using var transaction = await compiled.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var stored = await compiled
            .Set<GraphWorksetConventionTests.ConventionNode>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 12, cancellationToken);

        var graph = compiled
            .Graph<GraphWorksetConventionTests.ConventionGraph>()
            .InGraph(7)
            .Structural();

        var reachable = await graph.CanReachAsync(1, 12, cancellationToken);
        var unreachable = await graph.CanReachAsync(12, 1, cancellationToken);
        var frontier = await GraphWorksetConventionTests.ReadFrontierAsync(compiled, cancellationToken);
        var compiledDescriptor = GraphModelMapping.Get(
            compiled.Model,
            typeof(GraphWorksetConventionTests.ConventionGraph));

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Same(compiledModel, compiled.Model);
        Assert.Equal(
            runtime.FindAnnotation("Doka:Graph:Manifest")!.Value,
            compiledModel.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(descriptor.Identity, compiledDescriptor.Identity);
        Assert.Equal(
            PrivateProviderShape(runtime, descriptor.Workset),
            PrivateProviderShape(compiledModel, descriptor.Workset));

        AssertConventionMappings(compiledModel, descriptor.Workset);
        Assert.Equal(7, stored.GraphId);
        Assert.Equal(12, stored.Id);
        Assert.True(stored.Enabled);
        Assert.Equal(new Guid("00112233-4455-6677-8899-aabbccddeeff"), stored.HostToken);
        Assert.True(reachable);
        Assert.False(unreachable);
        Assert.Equal(new long[] { 1 }, frontier.Seed);
        Assert.True(frontier.SeedExhausted);
        Assert.Equal(11, frontier.Added);
        Assert.True(frontier.Advanced);
        Assert.Equal(
            new long[]
            {
                2,
                3,
                4,
                5,
                6,
                7,
                8,
                9,
                10,
                11,
                12,
            },
            frontier.Nodes);

        Assert.Equal(
            new (long, long)[]
            {
                (2, 3),
                (4, 5),
                (6, 7),
                (8, 9),
                (10, 11),
                (12, 12),
            },
            frontier.Sequences);

        Assert.True(frontier.Exhausted);
        Assert.Equal(0, frontier.RetainedRecords);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("DROP TEMPORARY TABLE", StringComparison.OrdinalIgnoreCase));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Same(transaction, compiled.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            compiled.Database.GetDbConnection()
                .State);

        Assert.Empty(compiled.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
