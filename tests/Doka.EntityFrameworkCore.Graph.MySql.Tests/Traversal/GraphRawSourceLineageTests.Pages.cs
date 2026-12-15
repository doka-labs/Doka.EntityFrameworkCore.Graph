namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    /// <summary>Uses two actual page bounds on each selected native server.</summary>
    public static TheoryData<string, int> Pages
    {
        get
        {
            var result = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, 1);
                result.Add(target.Alias, 2);
            }

            return result;
        }
    }

    /// <summary>Runs native access-path and authority controls once per selected server.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Pairs actual table-sharing and discriminator models with each native server.</summary>
    public static TheoryData<string, string> ModelShapes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "optional");
                result.Add(target.Alias, "tph");
            }

            return result;
        }
    }

    private static async ValueTask PrepareRelationAsync(
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.CurrentPage page,
        CancellationToken cancellationToken
    )
    {
        var row = Expression.Parameter(page.Source.Metadata.ClrType, "relationPreparation");
        using var prepared = await features.ProjectScalarsAsync(
            page,
            row,
            Array.Empty<Expression>(),
            cancellationToken);

        Assert.Equal(page.Count, prepared.Count);
    }

    private static IEnumerable<JsonElement> PlanTables(
        JsonElement value
    )
    {
        if (value.ValueKind is JsonValueKind.Object)
        {
            if (value.TryGetProperty("table_name", out _))
            {
                yield return value;
            }

            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var property in value.EnumerateObject())
            {
                foreach (var table in PlanTables(property.Value))
                {
                    yield return table;
                }
            }
        }
        else if (value.ValueKind is JsonValueKind.Array)
        {
            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var item in value.EnumerateArray())
            {
                foreach (var table in PlanTables(item))
                {
                    yield return table;
                }
            }
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool textLocator = false,
        bool nullableModel = false,
        string? modelShape = null,
        bool braceIdentifiers = false
    )
    {
        var configure = SelectModel(textLocator, nullableModel, modelShape, braceIdentifiers);

        var database = await _servers.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `RawLineageGraphs` (`Id`) VALUES (7), (8)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """INSERT INTO `RawLineageNodes` (`Id`, `GraphId`) VALUES (1, 7), (2, 7), (3, 8), (4, 8)""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(context, EdgeInsertSql(braceIdentifiers), cancellationToken);

            if (modelShape is "optional")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `RawLineageEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `Visible`, `Enabled`, `NullableNumber`)
                    VALUES (107, 7, 94, 1, 2, NULL, 1, 1, 99)
                    """,
                    cancellationToken);
            }
            else if (modelShape is "tph")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `RawLineageEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `Visible`, `Enabled`, `EntryKind`)
                    VALUES (107, 7, 95, 1, 2, 0, 1, 1, 'BASE')
                    """,
                    cancellationToken);
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static Action<ModelBuilder> SelectModel(
        bool textLocator,
        bool nullableModel,
        string? modelShape,
        bool braceIdentifiers
    ) => modelShape switch
    {
        "optional" => ConfigureOptionalModel,
        "tph" => ConfigureTphModel,
        _ => braceIdentifiers switch
        {
            true => ConfigureBraceIdentifiers,
            _ when textLocator => ConfigureTextLocator,
            _ when nullableModel => ConfigureNullableModel,
            _ => Configure,
        },
    };

    private static string EdgeInsertSql(
        bool braceIdentifiers
    )
    {
        var edgeTable = braceIdentifiers
            ? "`Odd{0}`"
            : "`RawLineageEdges`";

        var storageColumn = braceIdentifiers
            ? "`Storage{1}`"
            : "`Storage`";

        var graphColumn = braceIdentifiers
            ? "`Graph{3}`"
            : "`GraphId`";

        var idColumn = braceIdentifiers
            ? "`Id{2}`"
            : "`Id`";

        return $$"""
            INSERT INTO {{edgeTable}} ({{storageColumn}}, {{graphColumn}}, {{idColumn}}, `From`, `To`,
            `Cost`, `Visible`, `Enabled`)
            VALUES (100, 7, 90, 1, 2, 0, 0, 1), (101, 7, 11, 1, 2, 0, 1, 1), (102, 7, 12, 1, 2, 0, 1,
            1), (103, 7, 13, 1, 2, 0, 1, 1), (104, 7, 91, 1, 2, 0, 1, 0), (105, 7, 92, 1, 2, 0, 0, 1),
            (106, 8, 93, 3, 4, 0, 1, 1)
            """;
    }

    private static void ConfigureTextLocator(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Storage)
            .HasColumnType("varchar(16)")
            .HasMaxLength(16)
            .HasConversion(
                new ValueConverter<long, string>(value => value.ToString(CultureInfo.InvariantCulture), value => 100L));
    }

    private static void ConfigureBraceIdentifiers(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<RawLineageEdge>()
            .ToTable("Odd{0}");

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Storage)
            .HasColumnName("Storage{1}");

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.GraphId)
            .HasColumnName("Graph{3}");

        model
            .Entity<RawLineageEdge>()
            .Property(row => row.Id)
            .HasColumnName("Id{2}");
    }

    private static void ConfigureNullableModel(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<RawLineageEdge>()
            .Property<int?>("NullableNumber")
            .HasConversion(new NullFallbackConverter());
    }

    private static void ConfigureOptionalModel(
        ModelBuilder model
    )
    {
        ConfigureNullableModel(model);
        model
            .Entity<RawLineagePrincipal>()
            .ToTable("RawLineageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Storage);

        model
            .Entity<RawLineagePrincipal>()
            .Property(value => value.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<RawLineagePrincipal>()
            .Property(value => value.SharedNumber)
            .HasColumnName("NullableNumber")
            .HasConversion(new NullFallbackConverter());

        model
            .Entity<RawLineagePrincipal>()
            .HasOne(value => value.Detail)
            .WithOne()
            .HasForeignKey<RawLineageEdge>(value => value.Storage);

        model
            .Entity<RawLineagePrincipal>()
            .Navigation(value => value.Detail)
            .IsRequired(false);
    }

    private static void ConfigureTphModel(
        ModelBuilder model
    )
    {
        ConfigureNullableModel(model);
        model
            .Entity<RawLineageEdge>()
            .HasDiscriminator<string>("EntryKind")
            .HasValue<RawLineageEdge>("BASE")
            .HasValue<DerivedRawLineageEdge>("EDGE");

        model
            .Entity<RawLineageEdge>()
            .Property<string>("EntryKind")
            .HasMaxLength(16)
            .HasDefaultValue("EDGE");

        model
            .Entity<DerivedRawLineageEdge>()
            .Property<int?>("DerivedNumber");

        model.HasGraph<TphRawLineageGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RawLineageInstance>(source => source.HasGraphKey(value => value.Id));
            graph.Nodes<RawLineageNode>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<DerivedRawLineageEdge>(source =>
            {
                source
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.From)
                    .HasTarget(value => value.To)
                    .WhereSource(value => value.Enabled);

                source.Costs(GraphCosts.Int64("zero"), cost => cost.Read(value => value.Cost));
            });
        });
    }
}
