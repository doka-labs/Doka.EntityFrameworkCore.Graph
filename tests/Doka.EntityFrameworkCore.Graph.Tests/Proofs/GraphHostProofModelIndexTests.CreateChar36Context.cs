namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    private const string InventoryPrefix = "AddAnnotation(\"Doka:Graph:KnownAccessTypes\",";
    private const string EntryPrefix = "AddAnnotation(\"Doka:Graph:KnownAccessTypes:1\",";

    private const string SelectedAccessSource = "typeof(global::Doka.EntityFrameworkCore.Graph.Tests."
        + "GraphHostProofModelIndexTests.SelectedGraph)";

    private const string ForeignAccessSource = "typeof(global::Doka.EntityFrameworkCore.Graph.Tests."
        + "GraphHostProofModelIndexTests.ForeignGraph)";

    private static MappingContext CreateChar36Context(
        OfflineModelFixture fixture,
        bool installed,
        IModel? model = null
    )
    {
        var options = new DbContextOptionsBuilder<MappingContext>();
        options
            .UseMySql(
                "Server=127.0.0.1;Database=GraphAcceptance;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(11, 8, 0)),
                provider => provider
                    .DefaultGuidFormat(MySqlGuidFormat.Char36)
                    .UseGraphs())
            .AddInterceptors(fixture.Guard)
            .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>();

        if (model is not null)
        {
            options.UseModel(model);
        }

        return new MappingContext(options.Options)
        {
            Configuration = builder =>
            {
                ConfigureSplitInstances(builder, false, globalProof: true);

                if (installed)
                {
                    builder.HasGraph<SplitGraph>(graph => graph.UseInstalledWorksets("NeutralWork"));
                }
            },
        };
    }

    private static OperationalFact[] OperationalFacts(
        IModel model
    )
    {
        var descriptor = GraphModelMapping.Get(model, typeof(SplitGraph));
        descriptor.Workset.Validate(descriptor.Sources);

        return descriptor
            .Workset
            .Entities
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(Guid)
                && property.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                    ?.Value is true)
            .OrderBy(property => property.DeclaringType.Name, StringComparer.Ordinal)
            .ThenBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => new OperationalFact(
                property.ClrType,
                property.GetProviderClrType(),
                property.GetValueConverter()
                    ?.ProviderClrType,
                property.GetTypeMapping()
                    .Converter?.ProviderClrType,
                property.GetRelationalTypeMapping()
                    .StoreType))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static string[] FamilyChecks(
        MappingContext context
    ) => context
        .GetService<IDesignTimeModel>()
        .Model
        .GetEntityTypes()
        .Single(entity => entity.GetTableName() == "SplitInstanceProofs")
        .GetCheckConstraints()
        .Select(check => check.Sql)
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static IProperty FamilyAddress(
        MappingContext context,
        int index
    ) => context
        .GetService<IDesignTimeModel>()
        .Model
        .GetEntityTypes()
        .Single(entity => entity.GetTableName() == "RepresentationProofs")
        .FindProperty("GraphAddress" + index.ToString(CultureInfo.InvariantCulture))!;

    private static Dictionary<string, string> Generate(
        MappingContext context,
        string modelNamespace
    )
    {
        using var services = GraphModelParityTests.DesignServices(context);
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = modelNamespace,
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);
    }

    private static IModel ReadModel(
        Assembly assembly
    )
    {
        var type = assembly
            .GetTypes()
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private static string[] Facts(
        GraphHostProofModelIndex index
    ) => index
        .Entities
        .SelectMany(entity => entity.Properties.Select(property
            => entity.Metadata.Name
            + ":"
            + property.Metadata.DeclaringType.Name
            + ":"
            + property.Metadata.Name
            + ":"
            + property.OutputRoles
            + ":"
            + property.SnapshotComparer.Type))
        .Prepend(string.Join(",", index.Definitions.Select(definition => definition.AccessType.FullName)))
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Dictionary<string, string> Corrupt(
        Dictionary<string, string> sources,
        IModel model,
        IServiceProvider services,
        string fault
    ) => CorruptInventoryEntry(sources, fault)
        ?? CorruptInventoryAnnotations(sources, fault) ?? CorruptManifest(sources, model, services, fault);

    private static Dictionary<string, string>? CorruptInventoryEntry(
        Dictionary<string, string> sources,
        string fault
    )
    {
        var replacement = fault switch
        {
            "duplicate-inventory" => SelectedAccessSource,
            "foreign-inventory" => ForeignAccessSource,
            "invalid-access" => "typeof(string)",
            "null-access" => "null",
            "wrong-entry-type" => "\"wrong\"",
            "duplicate-inventory-token" => Quoted(typeof(SelectedGraph)),
            "foreign-inventory-token" => Quoted(typeof(ForeignGraph)),
            "non-access-token" => Quoted(typeof(string)),
            "unloadable-token" => "\"Doka.Missing:Doka.Missing.Graph\"",
            _ => null,
        };

        if (replacement is not null)
        {
            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(
                    EntryPrefix,
                    EntryPrefix + replacement + ");\n            AddAnnotation(\"Doka:Graph:IgnoredInventory:1\",",
                    StringComparison.Ordinal));
        }

        return null;
    }

    private static Dictionary<string, string>? CorruptInventoryAnnotations(
        Dictionary<string, string> sources,
        string fault
    )
    {
        if (fault is "wrong-inventory-type" or "inventory-count")
        {
            var value = fault is "wrong-inventory-type"
                ? "\"wrong\""
                : "0";

            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(
                    InventoryPrefix,
                    InventoryPrefix + value + ");\n            AddAnnotation(\"Doka:Graph:IgnoredInventory\",",
                    StringComparison.Ordinal));
        }

        if (fault is "missing-inventory" or "missing-entry" or "ordinal-alias")
        {
            var from = fault is "missing-inventory"
                ? "\"Doka:Graph:KnownAccessTypes"
                : "\"Doka:Graph:KnownAccessTypes:1\"";

            var to = fault switch
            {
                "ordinal-alias" => "\"Doka:Graph:KnownAccessTypes:01\"",
                "missing-entry" => "\"Doka:Graph:IgnoredInventory:1\"",
                _ => "\"Doka:Graph:IgnoredInventory",
            };

            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(from, to, StringComparison.Ordinal));
        }

        if (fault is "extra-inventory")
        {
            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(
                    InventoryPrefix,
                    "AddAnnotation(\"Doka:Graph:KnownAccessTypes:2\", "
                    + ForeignAccessSource
                    + ");\n            "
                    + InventoryPrefix,
                    StringComparison.Ordinal));
        }

        if (fault is "orphan-entry")
        {
            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair
                    .Value
                    .Replace(
                        InventoryPrefix,
                        "AddAnnotation(\"Doka:Graph:IgnoredInventory\",",
                        StringComparison.Ordinal)
                    .Replace("\"Doka:Graph:Manifest\"", "\"Doka:Graph:IgnoredManifest\"", StringComparison.Ordinal));
        }

        return null;
    }

    private static Dictionary<string, string> CorruptManifest(
        Dictionary<string, string> sources,
        IModel model,
        IServiceProvider services,
        string fault
    )
    {
        var manifest = (string)model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var helper = services.GetRequiredService<ICSharpHelper>();
        var original = helper.Literal(manifest);

        if (fault is "null-manifest-and-missing-inventory" or "integer-manifest-and-missing-inventory")
        {
            var wrongValue = fault is "null-manifest-and-missing-inventory"
                ? "null"
                : "42";

            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair
                    .Value
                    .Replace("\"Doka:Graph:KnownAccessTypes", "\"Doka:Graph:IgnoredInventory", StringComparison.Ordinal)
                    .Replace(original, wrongValue, StringComparison.Ordinal));
        }

        var root = JsonNode.Parse(manifest)!;

        switch (fault)
        {
            case "unknown-version": root[0] = 999; break;
            case "duplicate-token": root[1]![0]![0] = root[1]![1]![0]!.GetValue<string>(); break;
            case "record-arity":
                root[1]![0]!
                    .AsArray()
                    .RemoveAt(1); break;
        }

        var altered = helper.Literal(
            fault is "invalid-json"
                ? "["
                : root.ToJsonString());

        return sources.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(original, altered, StringComparison.Ordinal));
    }

    private static void Configure(
        ModelBuilder model,
        string mode,
        bool hostNodes = false,
        bool shared = false,
        int payloadLength = 16
    )
    {
        ConfigureProofTables(model, payloadLength);
        ConfigureProofDetails(model, shared);
        Declare<SelectedGraph>(model, mode, hostNodes);
        Declare<UnselectedGraph>(model, "none", hostNodes);
    }

    private static void ConfigureProofTables(
        ModelBuilder model,
        int payloadLength
    )
    {
        model
            .Entity<ProofScope>()
            .ToTable("ProofScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProofScope>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<ProofNode>()
            .ToTable("ProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProofNode>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<ProofNode>()
            .Property(row => row.Lifetime)
            .ValueGeneratedNever();

        model
            .Entity<ProofNode>()
            .Property(row => row.UnrelatedComputed)
            .HasMaxLength(payloadLength)
            .ValueGeneratedOnAddOrUpdate();

        model
            .Entity<ProofNode>()
            .Property(row => row.Version)
            .HasColumnName("ProofVersion")
            .ValueGeneratedOnAddOrUpdate()
            .Metadata
            .SetValueComparer(Bytes());

        model
            .Entity<ProofEdge>()
            .ToTable("ProofEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProofEdge>()
            .Property(row => row.LogicalId)
            .ValueGeneratedOnAdd();

        model
            .Entity<ProofEdge>()
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => row.FromStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<ProofEdge>()
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => row.ToStorageId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureProofDetails(
        ModelBuilder model,
        bool shared
    )
    {
        if (shared)
        {
            model
                .Entity<ProofDetails>()
                .ToTable("ProofNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<ProofDetails>()
                .Property(row => row.SharedVersion)
                .HasColumnName("ProofVersion")
                .ValueGeneratedOnAddOrUpdate()
                .Metadata
                .SetValueComparer(Bytes());

            model
                .Entity<ProofNode>()
                .HasOne(row => row.Details)
                .WithOne()
                .HasForeignKey<ProofDetails>(row => row.StorageId);
        }
        else
        {
            model
                .Entity<ProofNode>()
                .Ignore(row => row.Details);
        }
    }
}
