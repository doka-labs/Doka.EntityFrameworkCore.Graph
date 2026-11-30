namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves native equality for virtual canonical coordinates in the shared source compiler.</summary>
public sealed class GraphVirtualSourceLiteralTests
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

    /// <summary>
    /// A virtual family alias must agree with native comparison in source roots and the public node query.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public async Task CompareNativeAsync_VirtualScopeAlias_UsesNativeEqualityInSourceRootsAndPublicQueries(
        string target,
        bool generated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var ordinary = database.CreateContext();
        using var compiler = generated
            ? new GraphCompilerDriver()
            : null;

        var model = compiler is not null
            ? await GenerateAsync(
                ordinary,
                compiler,
                alterManifest: null,
                operationCancellationToken: cancellationToken)
            : null;

        await using var context = database.CreateContext(model: model);
        await InitializeAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var canonical = new ScopeKey("R\u00e9sum\u00e9", 7);
        var alias = new ScopeKey("RESUME", 7);
        var unrelated = new ScopeKey("Other", 7);
        var graph = context
            .Graph<VirtualGraph>()
            .InGraph(alias);

        var instance = graph.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Instance);
        var node = graph.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        using var observation = database.Probe.Observe();
        var present = false;

        // Act
        var native = await CompareNativeAsync(context, canonical.Family, alias.Family, cancellationToken);
        var canonicalRows = await ReadRowsAsync(context, instance, canonical, cancellationToken);
        var aliasRows = await ReadRowsAsync(context, instance, alias, cancellationToken);
        var nodeRows = await ReadRowsAsync(context, node, alias, cancellationToken);
        var unrelatedRows = await ReadRowsAsync(context, instance, unrelated, cancellationToken);
        var failure = await Record.ExceptionAsync(async () =>
        {
            present = await graph.ContainsNodeAsync(11L, cancellationToken);
        });

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, native.Equal);
        Assert.Equal("utf8mb4_unicode_ci", native.Collation);
        Assert.Equal(1, canonicalRows);
        Assert.Equal(1, aliasRows);
        Assert.Equal(1, nodeRows);
        Assert.Equal(0, unrelatedRows);
        Assert.Null(failure);
        Assert.True(present);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>The ordinary owner-anchored proof snapshot must keep the same virtual scope semantics.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CompareNativeAsync_ProtectedOrdinarySnapshot_AcceptsTheNativeVirtualScopeAlias(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await InitializeAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<VirtualGraph>()
            .InGraph(new ScopeKey("RESUME", 7));

        var binding = graph.Binding;
        var proof = binding.Descriptor.HostReadProofs.Single();
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(new ScopeKey("RESUME", 7)),
            [new MySqlGraphHostDomainProtection.SourceAddress(node, [7L, 11L])]);

        var participates = false;
        using var observation = database.Probe.Observe();

        // Act
        var native = await CompareNativeAsync(context, "R\u00e9sum\u00e9", "RESUME", cancellationToken);
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [request],
                cancellationToken);

            participates = protection
                .Witnesses[0]
                .SnapshotParticipation[0];

            await scope.CompleteAsync(cancellationToken);
        });

        if (failure is not null)
        {
            await scope.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes scope before await transaction.RollbackAsync(cancellationToken); and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
        // Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, native.Equal);
        Assert.Equal("utf8mb4_unicode_ci", native.Collation);
        Assert.Null(failure);
        Assert.True(participates);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Rejects missing or mismatched native anchors without opening a database connection.</summary>
    [Theory]
    [InlineData("missing-anchor")]
    [InlineData("wrong-store-type")]
    public async Task Get_GeneratedVirtualLiteral_RequiresItsQualifiedNativeAnchor(
        string variant
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=unused;User=root",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .Options;

        await using var ordinary = new NativeContext(options) { Configuration = Configure };
        using var compiler = new GraphCompilerDriver();
        var model = await GenerateAsync(
            ordinary,
            compiler,
            manifest =>
            {
                var native = manifest[1]![0]![12]![0]![5]![2]![0]![6]!;

                if (variant is "missing-anchor")
                {
                    native[7] = null;
                }
                else
                {
                    native[0] = "varchar(40)";
                }
            },
            operationCancellationToken: TestContext.Current.CancellationToken);

        await using var restored = new NativeContext(
            new DbContextOptionsBuilder<NativeContext>(options)
                .UseModel(model)
                .Options);

        // Act
        // WHY: Record.Exception completes this model-binding check before the reconstructed context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.Get(restored.Model, typeof(VirtualGraph)));

        // Assert
        var rejected = Assert.IsType<GraphMappingException>(failure);

        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("qualified native scalar alternative", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            ordinary.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            restored.Database.GetDbConnection()
                .State);
    }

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
        await context.Database.ExecuteSqlRawAsync(
            "SET collation_connection = 'utf8mb4_unicode_ci'",
            cancellationToken);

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
