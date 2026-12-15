namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Validates each independently selected healthy or corrupted compact native witness.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="required">Whether the shared-row navigation is required.</param>
    /// <param name="generated">Whether the query uses a generated model.</param>
    /// <param name="variant">The ordinary, healthy decoded-alias, or corrupted native-witness fixture.</param>
    [Theory]
    [MemberData(nameof(CompactOriginalCases))]
    public async Task ValidateAsync_CompactOriginalMaps_PreserveNativeIdentityAndCurrentWitness(
        string target,
        bool required,
        bool generated,
        string variant
    )
    {
        // Arrange
        var corruptSource = variant is "decoded-alias" or "corrupt-witness";
        var corruptWitness = variant is "corrupt-witness";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            required,
            false,
            true,
            cancellationToken,
            filters: !generated,
            compactOriginals: true);

        using var compiler = generated
            ? new GraphCompilerDriver()
            : null;

        IModel? compiledModel = null;

        if (generated)
        {
            await using var ordinary = database.CreateContext();
            await using var services = GraphWorksetModelTests.DesignServices(ordinary);
            var options = new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(NativeContext),
                ModelNamespace = "Doka.Graph.SharedReadBasis.Compact.Generated",
                Language = "C#",
                UseNullableReferenceTypes = true,
            };

            var files = services
                .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
                .Select(options)
                .GenerateModel(
                    ordinary.GetService<IDesignTimeModel>()
                        .Model,
                    options);

            var actualCompiler = compiler ?? throw new InvalidOperationException("The compiler owner is absent.");
            var compilation = await actualCompiler.CompileAsync(
                files.ToDictionary(file => file.Path, file => file.Code),
                additionalReferences: null,
                assemblyName: null,
                cancellationToken: cancellationToken);

            Assert.True(compilation.ExitCode == 0, compilation.Output);
            var type = compilation
                .Load()
                .GetTypes()
                .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                    && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

            compiledModel =
                (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        }

        await using var context = database.CreateContext(model: compiledModel);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        if (corruptSource)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `SharedRows` SET `Id`=11,`Enabled`=0 WHERE `Partition`='ALPHA' AND `Storage`=102",
                cancellationToken);
        }

        var expected = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7 && row.Enabled)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var adjacency = binding.Descriptor.Adjacency!;
        var role = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactOriginal);
        var map = new MySqlGraphMutationTable(
            context.Model.FindEntityType(role.EntityName)!,
            context.GetService<ISqlGenerationHelper>());

        var original = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));
        var storage = original
            .ScopedPrincipalTuple
            .Select((property, index) => (property, index))
            .Single(item => item.property.Name == nameof(Detail.Storage))
            .index;

        var physical = map.Column(original.WitnessTuple[storage].Metadata);
        var identity = $$"""{{map.Column(map.Property("S0"))}}=7 AND {{map.Column(map.Property("L0"))}}=11""";
        var graph = context
            .Graph<SharedGraph>()
            .InGraph(7L);

        var plan = await graph.PlanRebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var count = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""
            SELECT COUNT(*)
            FROM {{map.Address}}
            """,
            cancellationToken);

        var native = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT {{physical}} FROM {{map.Address}} WHERE {{identity}}""",
            cancellationToken);

        long[] decoded = [];
        long? foreignKeys = null;

        if (corruptSource)
        {
            decoded = await context
                .Set<Detail>()
                .Where(row => row.GraphId == 7 && row.Id == 11 && row.Partition == "ALPHA")
                .OrderBy(row => row.Storage)
                .Select(row => row.Storage)
                .ToArrayAsync(cancellationToken);
        }

        // WHY: Prime the same graph/context before corruption so a cached successful report cannot hide native drift.
        var priming = corruptWitness
            ? await graph.ValidateAsync(cancellationToken)
            : null;

        if (corruptWitness)
        {
            await transaction.CommitAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""UPDATE {{map.Address}} SET {{physical}}=102 WHERE {{identity}}""",
                cancellationToken);

            foreignKeys = await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT @@FOREIGN_KEY_CHECKS",
                cancellationToken);
        }

        await using var verification = corruptWitness
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // Act
        var report = await graph.ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Ready, plan.Readiness);
        Assert.Equal(expected.LongLength, count);
        Assert.Equal(101L, native);
        Assert.Equal(!corruptWitness, report.IsValid);

        if (corruptSource)
        {
            Assert.Equal([100L, 100L], decoded);
        }

        if (corruptWitness)
        {
            Assert.NotNull(priming);
            Assert.True(priming.IsValid);
            Assert.Equal(1L, foreignKeys);
            Assert.Contains(report.Findings, finding => finding.Code is GraphValidationCode.DerivedState);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
