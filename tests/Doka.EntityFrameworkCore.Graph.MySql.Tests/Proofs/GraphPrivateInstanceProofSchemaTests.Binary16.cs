namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    /// <summary>Combines direct and retry-buffered reads with tracked and untracked host materialization.</summary>
    public static TheoryData<string, bool, bool> BinaryReadModes => BinaryModes();

    /// <summary>Pairs ordinary and generated models with an opaque-byte graph identity.</summary>
    public static TheoryData<string, bool, byte[]> BinaryGraphByteIdentities
        => BinaryGraphIdentities(Convert.FromHexString("00112233445566778899AABBCCDDEEFF"));

    /// <summary>Pairs ordinary and generated models with a converted-GUID graph identity.</summary>
    public static TheoryData<string, bool, Guid> BinaryGraphGuidIdentities
        => BinaryGraphIdentities(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"));

    /// <summary>Keeps the two independent boolean dimensions finite for each selected native engine.</summary>
    private static TheoryData<string, bool, bool> BinaryModes()
    {
        var cases = new TheoryData<string, bool, bool>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            cases.Add(target.Alias, false, false);
            cases.Add(target.Alias, false, true);
            cases.Add(target.Alias, true, false);
            cases.Add(target.Alias, true, true);
        }

        return cases;
    }

    /// <summary>Pairs each selected native engine with ordinary and generated models for one graph identity.</summary>
    private static TheoryData<string, bool, T> BinaryGraphIdentities<T>(
        T value
    )
    {
        var cases = new TheoryData<string, bool, T>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            cases.Add(target.Alias, false, value);
            cases.Add(target.Alias, true, value);
        }

        return cases;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves provider bytes before user conversion across the real Graph Host-save boundary, for
    /// public queries and generated models.</summary>
    [Theory]
    [MemberData(nameof(BinaryGraphByteIdentities))]
    [MemberData(nameof(BinaryGraphGuidIdentities))]
    public async Task SaveGraphHostChangesAsync_FixedBinaryGraphIdentity_SurvivesHostSaveAndGeneratedModels<T>(
        string target,
        bool compiled,
        T value
    )
        where T : notnull
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureFixedBinaryGraph<T>,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken);

        IModel? runtimeModel = null;
        using var compiler = new GraphCompilerDriver();

        if (compiled)
        {
            await using var design = database.CreateContext();
            await using var services = GraphWorksetModelTests.DesignServices(design);
            var options = new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(NativeContext),
                ModelNamespace = "Doka.Graph.Binary16.Compiled",
                Language = "C#",
                UseNullableReferenceTypes = true,
            };

            var files = services
                .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
                .Select(options)
                .GenerateModel(
                    design.GetService<IDesignTimeModel>()
                        .Model,
                    options);

            var compilation = await compiler.CompileAsync(
                files.ToDictionary(file => file.Path, file => file.Code),
                additionalReferences: null,
                assemblyName: null,
                cancellationToken);

            var type = compilation
                .Load()
                .GetTypes()
                .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                    && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

            runtimeModel =
                (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        }

        await using var context = database.CreateContext(model: runtimeModel);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await NativeDatabase.InsertMappedFixtureRowAsync(
            context,
            context.Model.FindEntityType(typeof(RangeA<T>))!.Name,
            new Dictionary<string, object>
            {
                ["Id"] = value,
                ["Revision"] = Guid.NewGuid(),
                ["Incarnation"] = Guid.NewGuid(),
            },
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var owner = await context
            .Set<RangeA<T>>()
            .SingleAsync(cancellationToken);

        // WHY: The Host advances its declared version in the same EF save as the relevant node write.
        context
            .Entry(owner)
            .Property<Guid>("Revision")
            .CurrentValue = Guid.NewGuid();

        context.Add(
            new RangeNode<T>
            {
                Id = 1,
                Kind = 0,
                GraphId = value,
            });

        var scope = context
            .Graph<RangeGraph<T>>()
            .InGraph(new RangeKey<T>(0, value))
            .Structural();

        var expectedBytes = value switch
        {
            byte[] bytes => bytes,
            Guid guid => guid.ToByteArray(),
            _ => throw new InvalidOperationException("The fixed binary scenario requires bytes or a converted GUID."),
        };

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

        var keys = await scope
            .Nodes
            .Join(
                context
                    .Set<RangeNode<T>>()
                    .AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (_, row) => row.GraphId)
            .ToListAsync(cancellationToken);

        var host = await context
            .Set<RangeA<T>>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stored = await context
            .Database
            .SqlQuery<string>($"SELECT HEX(`GraphId`) AS `Value` FROM `RangeNodes` WHERE `Id` = 1")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.Equal(value, Assert.Single(keys));
        Assert.Equal(value, host.Id);
        Assert.Equal(Convert.ToHexString(expectedBytes), stored);
        Assert.IsType<MySqlBinaryByteArrayTypeMapping>(
            context.Model.FindEntityType(typeof(RangeNode<T>))!.FindProperty(nameof(RangeNode<>.GraphId))!
                .GetRelationalTypeMapping());

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void ConfigureFixedBinaryGraph<T>(
        ModelBuilder model
    )
        where T : notnull
    {
        ConfigureRange<T>(model, "binary(16)", "binary(16)", "binary(16)", globalProof: false);
        model
            .Entity<RangeA<T>>()
            .Property<Guid>("Revision");

        model
            .Entity<RangeA<T>>()
            .Property<Guid>("Incarnation");

        model.HasGraph<RangeGraph<T>>(graph =>
        {
            graph.Instances<RangeA<T>>(owner => owner
                .HasVersion<Guid>("Revision")
                .HasIncarnation<Guid>("Incarnation"));

            graph.HasHostReadProof<RangeKey<T>>(
                "fixed-binary-host-domain",
                proof => proof
                    .FromInstance<RangeA<T>>()
                    .Nodes<RangeNode<T>>());
        });

        if (typeof(T) == typeof(Guid))
        {
            // WHY: Deliberately little-endian user bytes detect accidental double GUID adaptation.
            model
                .Entity<RangeA<T>>()
                .Property(row => row.Id)
                .HasConversion<GuidToBytesConverter>();

            model
                .Entity<RangeB<T>>()
                .Property(row => row.Id)
                .HasConversion<GuidToBytesConverter>();

            model
                .Entity<RangeNode<T>>()
                .Property(row => row.GraphId)
                .HasConversion<GuidToBytesConverter>();
        }
    }
}
