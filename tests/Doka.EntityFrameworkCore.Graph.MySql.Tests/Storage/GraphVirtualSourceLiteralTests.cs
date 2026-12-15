namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves native equality for virtual canonical coordinates in the shared source compiler.</summary>
public sealed partial class GraphVirtualSourceLiteralTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphVirtualSourceLiteralTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Exercises each selected server with ordinary and actual generated metadata.</summary>
    public static TheoryData<string, bool> Models
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Uses the existing owned native server selection for protected ordinary snapshots.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    private static async Task<int> ReadRowsAsync(
        NativeContext context,
        GraphSourceDescriptor source,
        ScopeKey key,
        CancellationToken cancellationToken
    )
    {
        var root = MySqlGraphSourceQuery.Root(context, source, GraphInstanceKey.Of(key));
        var row = Expression.Parameter(root.ElementType, "selected");
        var query = MySqlGraphSourceQuery.Select<long>(root, Expression.Lambda(Expression.Constant(1L), row));
        var rows = await query.ToListAsync(cancellationToken);

        return rows.Count;
    }

    private static async Task<(long Equal, string Collation)> CompareNativeAsync(
        DbContext context,
        string first,
        string second,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT @first = @second, @@collation_connection";
        command.Parameters.Add(new MySqlParameter("first", MySqlDbType.VarChar) { Value = first });
        command.Parameters.Add(new MySqlParameter("second", MySqlDbType.VarChar) { Value = second });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The actual native comparison did not return its scalar row.");
        }

        return (Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture), reader.GetString(1));
    }

    private static async Task InitializeAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET collation_connection = 'utf8mb4_unicode_ci'", cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `VirtualGraphs` (`Id`, `Revision`, `Incarnation`) VALUES (7, 'v1', 101)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `VirtualNodes` (`GraphId`, `Id`) VALUES (7, 11)",
            cancellationToken);
    }

    private static async Task<IModel> GenerateAsync(
        NativeContext ordinary,
        GraphCompilerDriver compiler,
        Action<JsonNode>? alterManifest,
        CancellationToken operationCancellationToken
    )
    {
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.VirtualScope.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        var files = generated.ToDictionary(file => file.Path, file => file.Code);

        if (alterManifest is not null)
        {
            var manifest = (string)ordinary
                .GetService<IDesignTimeModel>()
                .Model
                .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

            var root = JsonNode.Parse(manifest)!;
            alterManifest(root);
            var helper = services.GetRequiredService<ICSharpHelper>();
            files = files.ToDictionary(
                file => file.Key,
                file => file.Value.Replace(
                    helper.Literal(manifest),
                    helper.Literal(root.ToJsonString()),
                    StringComparison.Ordinal));
        }

        var compilation = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: operationCancellationToken);

        var modelType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var singleton = modelType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException("The actual generated model has no singleton property.");

        return singleton.GetValue(null) as IModel
            ?? throw new InvalidOperationException("The actual generated model singleton has the wrong type.");
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        ConfigureTables(model);

        var key = GraphKey.Components(
            (ScopeKey value) => new
            {
                value.Family,
                value.Id,
            },
            parts => new ScopeKey(parts.Family, parts.Id));

        model.HasGraph<VirtualGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Instance>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Family = "R\u00e9sum\u00e9",
                        row.Id,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<Node>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Family = "R\u00e9sum\u00e9",
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.Edges<Edge>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Family = "R\u00e9sum\u00e9",
                        Id = row.GraphId,
                    })
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<ScopeKey>(
                "native",
                proof => proof
                    .FromInstance<Instance>()
                    .Nodes<Node>()
                    .Edges<Edge>());
        });
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Instance>()
            .ToTable("VirtualGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Instance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Instance>()
            .Property(row => row.Revision)
            .IsRequired()
            .HasMaxLength(40)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<Node>()
            .ToTable("VirtualNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Edge>()
            .ToTable("VirtualEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            });
    }

    /// <summary>Identifies a graph by one virtual family and one actual mapped native coordinate.</summary>
    /// <param name="Family">The canonical virtual family.</param>
    /// <param name="Id">The mapped graph identifier.</param>
    public readonly record struct ScopeKey(
        string Family,
        long Id
    );

    /// <summary>Selects the actual composite graph scope while keeping node identity narrow.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VirtualGraph : GraphAccess<ScopeKey, long>;

    /// <summary>Stores the actual mapped graph instance and its independent opaque proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets the physical graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-owned version value.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets the independently owned lifetime value.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Stores one complete physical participant with no materialization requirement.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets its mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its mapped node coordinate.</summary>
        public long Id { get; set; }
    }

    /// <summary>Declares the same graph scope for ordinary simple directed relationships.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        /// <summary>Gets or sets its mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual source endpoint.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the actual target endpoint.</summary>
        public long ToId { get; set; }
    }
}
