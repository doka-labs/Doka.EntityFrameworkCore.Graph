namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphSharedSourceAcceptanceTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesHostStorageId = ["HostStorageId"];
    private static readonly string[] s_namesNodesAlphaNodesBeta = ["NodesAlpha", "NodesBeta"];
    private static readonly string[] s_namesWindowsAlphaWindowsBeta = ["WindowsAlpha", "WindowsBeta"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_NamedMainSources_BindTheSelectedEfRootsWithoutOpeningAConnection(
        bool hostNodes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureMain(model, hostNodes));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var instance = descriptor.Sources.Single(source => source.Kind == GraphSourceKind.Instance);
        var node = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);
        var edge = descriptor.Sources.Single(source => source.Kind == GraphSourceKind.Edge);
        var sql = context
            .Set<BasicNode>("NamedNodes")
            .Where(row => row.Id == 17)
            .ToQueryString();

        // Assert
        Assert.Equal("NamedScopes", instance.Metadata.Name);
        Assert.Equal("NamedNodes", node.Metadata.Name);
        Assert.Equal("NamedEdges", edge.Metadata.Name);
        Assert.Equal(
            hostNodes
                ? GraphSourceKind.HostNode
                : GraphSourceKind.Node,
            node.Kind);

        Assert.All(
            descriptor.Sources,
            source =>
            {
                Assert.True(source.Metadata.HasSharedClrType);
                Assert.Same(context.Model.FindEntityType(source.Metadata.Name), source.Metadata);
            });

        Assert.Contains(
            node.Roles,
            role => role.Kind == GraphRoleKind.EntityProjection
                && role.ValueType == typeof(BasicNode)
                && role.NavigationName is null);

        Assert.Equal(
            "GraphId",
            node.GraphKey!.Properties.Single()
                .Name);

        Assert.Equal(
            "Id",
            node.Key!.Properties.Single()
                .Name);

        Assert.Equal(
            "FromId",
            edge.SourceKey!.Properties.Single()
                .Name);

        Assert.Equal(
            "ToId",
            edge.TargetKey!.Properties.Single()
                .Name);

        Assert.Contains("NamedNodes", sql, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_SameCLRRoots_StayDistinctAndRepeatedNamedSelectionMergesOnlyTheSelectedRoot()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureDualNodes);

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var nodes = descriptor
            .Sources
            .Where(source => source.Kind == GraphSourceKind.Node)
            .OrderBy(source => source.Metadata.Name, StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.Equal(s_namesNodesAlphaNodesBeta, nodes.Select(source => source.Metadata.Name));
        Assert.Equal(
            2,
            nodes
                .Select(source => source.Path)
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.All(nodes, source => Assert.Equal(typeof(BasicNode), source.Metadata.ClrType));
        Assert.NotSame(nodes[0].Metadata, nodes[1].Metadata);
        Assert.Equal(
            "IsActive",
            nodes[0]
                .Roles
                .Single(role => role.Kind == GraphRoleKind.SourceFilter)
                .Properties
                .Single()
                .Name);

        Assert.Equal(
            "TenantId",
            nodes[1]
                .Roles
                .Single(role => role.Kind == GraphRoleKind.SourceFilter)
                .Properties
                .Single()
                .Name);

        Assert.All(
            nodes,
            source => Assert.Single(
                source.Roles,
                role =>
                    role.Kind == GraphRoleKind.EntityProjection));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing-name", "MissingNodes")]
    [InlineData("wrong-clr-type", "exact selected CLR type")]
    [InlineData("omitted-name", "explicit EF entity name")]
    public void Descriptor_MissingWronglyTypedAndAmbiguousUnnamedRoots_FailBeforeAnyConnectionAttempt(
        string variant,
        string expectedMessage
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MapShared<BasicScope>(model, "NamedScopes", row => row.Id);
            MapShared<BasicNode>(model, "NodesAlpha", row => row.StorageId);
            MapShared<BasicNode>(model, "NodesBeta", row => row.StorageId);
            MapShared<BasicEdge>(model, "NamedEdges", row => row.StorageId);
            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>("NamedScopes", instance => instance.HasGraphKey(row => row.Id));

                if (variant == "omitted-name")
                {
                    graph.Nodes<BasicNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));
                }
                else
                {
                    graph.Nodes<BasicNode>(
                        variant == "missing-name"
                            ? "MissingNodes"
                            : "NamedEdges",
                        node => node
                            .HasGraphKey(row => row.GraphId)
                            .HasNodeKey(row => row.Id));
                }
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => OfflineModelFixture.Descriptor<BasicGraph>(context));

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(error);
        Assert.Equal(GraphMappingFailureReason.UnmappedProperty, mapping.Reason);
        Assert.Contains(expectedMessage, mapping.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_NamedNavigationProjection_UsesItsActualTargetWithoutCreatingNodeParticipation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MapShared<BasicScope>(model, "NamedScopes", row => row.Id);
            MapShared<BasicNode>(model, "ProjectedHost", row => row.StorageId);
            MapShared<BasicNode>(model, "OtherHost", row => row.StorageId);
            MapShared<SharedParticipation>(model, "Participation", row => row.StorageId);
            model
                .SharedTypeEntity<BasicNode>("ProjectedHost")
                .HasQueryFilter(row => row.TenantId == 7);

            model
                .SharedTypeEntity<SharedParticipation>("Participation")
                .HasOne("ProjectedHost", nameof(SharedParticipation.Host))
                .WithMany()
                .HasForeignKey(nameof(SharedParticipation.HostStorageId));

            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>("NamedScopes", instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<SharedParticipation>(
                    "Participation",
                    node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .HasEntity(row => row.Host));
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = descriptor.Sources.Single(source => source.Kind == GraphSourceKind.Node);
        var projection = node.Roles.Single(role => role.Kind == GraphRoleKind.EntityProjection);
        var navigation = node.Metadata.FindNavigation(projection.NavigationName!)!;
        var sql = context
            .Set<SharedParticipation>("Participation")
            .Select(row => row.Host)
            .ToQueryString();

        // Assert
        Assert.Equal("ProjectedHost", navigation.TargetEntityType.Name);
        Assert.Equal(typeof(BasicNode), projection.ValueType);
        Assert.Equal(nameof(SharedParticipation.Host), projection.NavigationName);
        Assert.Equal(s_namesHostStorageId, projection.Properties.Select(property => property.Name));
        Assert.DoesNotContain(descriptor.Sources, source => source.Metadata.ClrType == typeof(BasicNode));
        Assert.DoesNotContain(node.Roles, role => role.Kind == GraphRoleKind.SourceFilter);
        Assert.NotEmpty(navigation.TargetEntityType.GetDeclaredQueryFilters());
        Assert.Contains("ProjectedHost", sql, StringComparison.Ordinal);
        Assert.Contains("TenantId", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("OtherHost", sql, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_UnmappedProjectionConstruction_IsRejectedFromAnExplicitlyNamedSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureMain(model, false);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(
                "NamedNodes",
                node => node
                    .HasEntity(row => new SharedProjection { Id = row.Id })));
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => OfflineModelFixture.Descriptor<BasicGraph>(context));

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(error);
        Assert.Contains("existing reference navigation", mapping.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_NamedNestedSources_KeepDistinctWindowRootsAndTheirActualOwnerPaths()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureTemporal(model));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<RouteGraph>(context);
        var edge = descriptor.Sources.Single(source => source.Kind == GraphSourceKind.Edge);
        var windows = descriptor
            .Sources
            .Where(source => source.Metadata.ClrType == typeof(EdgeWindow))
            .OrderBy(source => source.Metadata.Name, StringComparer.Ordinal)
            .ToArray();

        var recurrence = descriptor.Sources.Single(source => source.Kind == GraphSourceKind.Recurrence);
        var exception = descriptor.Sources.Single(source => source.Metadata.Name == "NamedExceptions");
        var segment = descriptor.Sources.Single(source => source.Kind == GraphSourceKind.DurationSection);
        var design = GraphModelMapping.Get(
            context.GetService<IDesignTimeModel>()
                .Model,
            typeof(RouteGraph));

        // Assert
        Assert.Equal(s_namesWindowsAlphaWindowsBeta, windows.Select(source => source.Metadata.Name));
        Assert.Equal(
            2,
            windows
                .Select(source => source.Path)
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.All(windows, source => Assert.Equal(edge.Path, source.OwnerPath));
        Assert.Equal("NamedRules", recurrence.Metadata.Name);
        Assert.Equal(edge.Path, recurrence.OwnerPath);
        Assert.Equal(recurrence.Path, exception.OwnerPath);
        Assert.Equal("NamedSegments", segment.Metadata.Name);
        Assert.Equal(edge.Path, segment.OwnerPath);
        Assert.Equal(
            "RuleId",
            exception
                .Roles
                .Single(role => role.Kind == GraphRoleKind.WindowRuleOwner)
                .Properties
                .Single()
                .Name);

        Assert.Equal(
            "EdgeId",
            segment
                .Roles
                .Single(role => role.Kind == GraphRoleKind.DurationEdgeOwner)
                .Properties
                .Single()
                .Name);

        Assert.Equal(GraphModelParityTests.Facts(descriptor), GraphModelParityTests.Facts(design));
        Assert.All(
            descriptor.Sources,
            source => Assert.Same(
                context.Model.FindEntityType(source.Metadata.Name),
                source.Metadata));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("interval")]
    [InlineData("recurrence")]
    [InlineData("exception")]
    [InlineData("segment")]
    public void Descriptor_EveryNamedNestedFactory_ResolvesItsExplicitRootInsteadOfAnotherClrMatch(
        string missingFeature
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureTemporal(model, missingFeature));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => OfflineModelFixture.Descriptor<RouteGraph>(context));

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(error);
        Assert.Equal(GraphMappingFailureReason.UnmappedProperty, mapping.Reason);
        Assert.Contains("Missing-" + missingFeature, mapping.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task Descriptor_ActualGeneratedCompiledModel_PreservesNamedSameClrRootsAndRuntimeDesignParity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(ConfigureDualNodes);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.NamedSharedSources",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var runtime = OfflineModelFixture.Descriptor<BasicGraph>(ordinary);
        var designModel = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var design = GraphModelMapping.Get(designModel, typeof(BasicGraph));
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(designModel, options);

        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var modelType = result
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)modelType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiledContext = fixture.Create(model: model);
        var compiled = OfflineModelFixture.Descriptor<BasicGraph>(compiledContext);
        var nodeNames = compiled
            .Sources
            .Where(source => source.Kind == GraphSourceKind.Node)
            .Select(source => source.Metadata.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(s_namesNodesAlphaNodesBeta, nodeNames);
        Assert.Equal(GraphModelParityTests.Facts(runtime), GraphModelParityTests.Facts(design));
        Assert.Equal(GraphModelParityTests.Facts(runtime), GraphModelParityTests.Facts(compiled));
        Assert.Equal(
            ordinary.Model.FindAnnotation("Doka:Graph:Manifest")!.Value,
            designModel.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(
            ordinary.Model.FindAnnotation("Doka:Graph:Manifest")!.Value,
            model.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.All(
            compiled.Sources,
            source =>
                Assert.Same(model.FindEntityType(source.Metadata.Name), source.Metadata));

        Assert.All(compiled.Sources, source => Assert.True(source.Metadata.HasSharedClrType));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Exercises named instance, node and edge roots through the real provider model conventions.</summary>
    private static void ConfigureMain(
        ModelBuilder model,
        bool hostNodes
    )
    {
        MapShared<BasicScope>(model, "NamedScopes", row => row.Id);
        MapShared<BasicNode>(model, "NamedNodes", row => row.StorageId);
        MapShared<BasicEdge>(model, "NamedEdges", row => row.StorageId);
        model.HasGraph<BasicGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>("NamedScopes", instance => instance.HasGraphKey(row => row.Id));

            if (hostNodes)
            {
                graph.HostNodes<BasicNode>("NamedNodes", ConfigureNode);
            }
            else
            {
                graph.Nodes<BasicNode>("NamedNodes", ConfigureNode);
            }

            graph.Edges<BasicEdge>(
                "NamedEdges",
                edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigureNode(
        NodeBuilder<BasicNode> node
    ) => node
        .HasGraphKey(row => row.GraphId)
        .HasNodeKey(row => row.Id)
        .HasEntity(row => row);

    /// <summary>Repeats one named source after adding another root of the same CLR type.</summary>
    private static void ConfigureDualNodes(
        ModelBuilder model
    )
    {
        MapShared<BasicScope>(model, "NamedScopes", row => row.Id);
        MapShared<BasicNode>(model, "NodesAlpha", row => row.StorageId);
        MapShared<BasicNode>(model, "NodesBeta", row => row.StorageId);
        model.HasGraph<BasicGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>("NamedScopes", instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<BasicNode>(
                "NodesAlpha",
                node =>
                {
                    ConfigureNode(node);
                    node.WhereSource(row => row.IsActive);
                });

            graph.Nodes<BasicNode>(
                "NodesBeta",
                node =>
                {
                    ConfigureNode(node);
                    node.WhereSource(row => row.TenantId == 7);
                });
        });

        model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>("NodesAlpha", ConfigureNode));
    }

    /// <summary>Selects nested sources by actual EF name with independent invalid-name controls.</summary>
    private static void ConfigureTemporal(
        ModelBuilder model,
        string? missingFeature = null
    )
    {
        MapShared<RouteScope>(model, "TemporalScopes", row => row.Id);
        MapShared<RouteNode>(
            model,
            "TemporalNodes",
            row => new
            {
                row.GraphId,
                row.Id,
            });

        MapShared<RouteEdge>(
            model,
            "TemporalEdges",
            row => new
            {
                row.GraphId,
                row.Id,
            });

        MapShared<EdgeWindow>(model, "WindowsAlpha", row => row.StorageId);
        MapShared<EdgeWindow>(model, "WindowsBeta", row => row.StorageId);
        MapShared<PeriodicRow>(
            model,
            "NamedRules",
            row => new
            {
                row.GraphId,
                row.Id,
            });

        MapShared<RuleExclusion>(model, "NamedExceptions", row => row.StorageId);
        MapShared<DurationRow>(model, "NamedSegments", row => row.StorageId);
        model.HasGraph<RouteGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RouteScope>("TemporalScopes", instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<RouteNode>(
                "TemporalNodes",
                node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

            graph.Edges<RouteEdge>(
                "TemporalEdges",
                edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<EdgeWindow>(
                            SelectedName("WindowsAlpha", "interval", missingFeature),
                            window => window
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                        .Intervals<EdgeWindow>(
                            "WindowsBeta",
                            window => window
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc))
                        .Recurring<PeriodicRow>(
                            SelectedName("NamedRules", "recurrence", missingFeature),
                            rule => rule
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.EdgeId)
                                .HasRuleKey(row => row.Id)
                                .OnClearDeleteRow()
                                .Read(row => new GraphRecurrence.UtcPeriodic(
                                    new GraphTimeWindow(row.FirstFromUtc, row.FirstUntilUtc),
                                    row.Period,
                                    new GraphRecurrenceBounds(row.Count, row.UntilUtc, null)))
                                .Exceptions<RuleExclusion>(
                                    SelectedName("NamedExceptions", "exception", missingFeature),
                                    window => window
                                        .HasGraphKey(row => row.GraphId)
                                        .HasRuleKey(row => row.RuleId)
                                        .HasWindow(row => row.FromUtc, row => row.UntilUtc))))
                    .Durations(
                        RouteGraph.Profile,
                        duration => duration
                            .Segments<DurationRow>(
                                SelectedName("NamedSegments", "segment", missingFeature),
                                segment => segment
                                    .HasGraphKey(row => row.GraphId)
                                    .HasEdgeKey(row => row.EdgeId)
                                    .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                                    .HasKind(row => row.Kind)
                                    .HasBaseDuration(row => row.BaseDuration))));
        });
    }

    private static string SelectedName(
        string name,
        string feature,
        string? missingFeature
    ) => feature == missingFeature
        ? "Missing-" + feature
        : name;

    private static void MapShared<TEntity>(
        ModelBuilder model,
        string name,
        Expression<Func<TEntity, object?>> key
    )
        where TEntity : class => model
        .SharedTypeEntity<TEntity>(name)
        .ToTable(name)
        .UseStorageEngine("InnoDB")
        .HasKey(key);

    public sealed class SharedParticipation
    {
        public long StorageId { get; init; }
        public Guid GraphId { get; init; }
        public long Id { get; init; }
        public long HostStorageId { get; init; }
        public BasicNode Host { get; init; } = null!;
    }

    public sealed class SharedProjection
    {
        public long Id { get; set; }
    }
}
