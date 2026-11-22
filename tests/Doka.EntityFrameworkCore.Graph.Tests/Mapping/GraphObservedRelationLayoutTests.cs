namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks exact incoming principal metadata without granting or executing a source read.</summary>
public sealed class GraphObservedRelationLayoutTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesAltBAltA = ["AltB", "AltA"];
    private static readonly string[] s_namesId = ["Id"];
    private static readonly string[] s_namesL0P0P1P2 = ["L0", "P0", "P1", "P2"];
    private static readonly string[] s_namesStorageId = ["StorageId"];
    private static readonly string[] s_namesStorageIdAltAAltBId = ["StorageId", "AltA", "AltB", "Id"];

    /// <summary>Promotes alternate incoming fields and keeps direct and joined purposes distinct.</summary>
    [Fact]
    public void ObservedLayout_IncomingAlternateKeys_UseTheActualPrincipalCarrierAndPreservePurposeOccurrences()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<LookupGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        // Act
        var joined = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var direct = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.TargetKey!);
        var foreignText = GraphWorksetDescriptor
            .AddressFields(definition, dependent)
            .Single(field => field.Origin.Name == nameof(LookupEdge.FromA));

        // Assert
        Assert.Equal(24, foreignText.Origin.GetMaxLength());
        Assert.Equal(foreignText.Origin.GetMaxLength(), foreignText.Carrier.GetMaxLength());
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, joined.Endpoint.BindingKind);
        Assert.Equal(GraphEndpointBindingKind.Direct, direct.Endpoint.BindingKind);
        Assert.Same(dependent, joined.DependentSource);
        Assert.Same(dependent.SourceKey, joined.Endpoint);
        Assert.Same(dependent.TargetKey, direct.Endpoint);
        Assert.Same(joined.Source, direct.Source);
        Assert.NotSame(joined.Endpoint, direct.Endpoint);
        Assert.Equal(s_namesStorageIdAltAAltBId, joined.Fields.Select(field => field.Origin.Name));
        Assert.Equal(s_namesL0P0P1P2, joined.Fields.Select(field => field.Carrier.Name));
        Assert.Same(
            context.Model.FindEntityType(definition.Workset.NodeEntityName)!.FindProperty("OperationId"),
            joined.OperationId);

        Assert.Same(
            context.Model.FindEntityType(definition.Workset.NodeEntityName)!.FindProperty("Sequence"),
            joined.Sequence);

        Assert.Equal(typeof(Guid), joined.OperationId.ClrType);
        Assert.Equal(typeof(long), joined.Sequence.ClrType);
        Assert.Equal(s_namesStorageId, Origins(joined, joined.PrimaryKey));
        Assert.Equal(s_namesAltBAltA, Origins(joined, joined.PrincipalKey));
        Assert.Equal(s_namesId, Origins(direct, direct.PrincipalKey));
        Assert.Equal(s_namesId, Origins(joined, joined.CanonicalKey));
        Assert.Equal(joined.CanonicalKey, direct.CanonicalKey);
        Assert.Equal((byte)7, joined.Source.Key!.Components[0].Literal!.Value);
        Assert.Equal(1, joined.Source.Key.Components[1].Index);
        Assert.Equal(typeof(LookupBase), joined.Fields[0].Origin.DeclaringType.ClrType);
        Assert.Equal(typeof(LookupBase), joined.Fields[1].Origin.DeclaringType.ClrType);
        Assert.Equal(
            24,
            joined
                .Fields[1]
                .Carrier
                .GetMaxLength());

        Assert.True(
            joined
                .Fields[1]
                .Carrier
                .IsFixedLength());

        Assert.False(
            joined
                .Fields[1]
                .Carrier
                .IsUnicode());

        Assert.Equal(
            joined
                .Fields[1]
                .Origin
                .GetRelationalTypeMapping()
                .StoreType,
            joined
                .Fields[1]
                .Carrier
                .GetRelationalTypeMapping()
                .StoreType);

        Assert.DoesNotContain(joined.Fields, field => field.Origin.Name == nameof(LookupNode.Payload));
        Assert.All(
            joined.Fields,
            field => Assert.Same(
                joined.Source.Metadata.FindProperty(field.Origin.Name),
                field.Origin));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Different source properties retain every use even when native storage shares one column.</summary>
    [Fact]
    public void ObservedLayout_IncomingPhysicalAliases_KeepDistinctPropertyUsesAndLookupOrdinals()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureAliases);
        var definition = OfflineModelFixture.Descriptor<AliasGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        // Act
        var from = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var to = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.TargetKey!);
        var first = from.Fields[from.PrincipalKey[0]];
        var second = to.Fields[to.PrincipalKey[0]];

        // Assert
        Assert.Equal(nameof(AliasOwner.Alt), first.Origin.Name);
        Assert.Equal(nameof(AliasNode.Alt), second.Origin.Name);
        Assert.NotSame(from.Source, to.Source);
        Assert.NotSame(from.Source.Metadata, to.Source.Metadata);
        Assert.NotSame(first.Origin, second.Origin);
        Assert.NotSame(first.Carrier, second.Carrier);
        Assert.Equal(from.Source.Metadata.GetTableName(), to.Source.Metadata.GetTableName());
        Assert.Equal(first.Origin.GetColumnName(), second.Origin.GetColumnName());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Incoming copied fields share the existing physical NULL, facet and codec authority.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ObservedLayout_IncomingSharedTableKey_KeepsItsNativeNullableCodecAndSentinel(
        bool optional
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureShared(model, optional));
        var definition = OfflineModelFixture.Descriptor<SharedGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var stamp = new DateTimeOffset(638700000000000000L, TimeSpan.Zero);

        // Act
        var layout = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var field = layout.Fields[Assert.Single(layout.PrincipalKey)];
        var codec = field.Carrier.GetRelationalTypeMapping()
            .Converter!;

        // Assert
        Assert.Equal(nameof(SharedNode.When), field.Origin.Name);
        Assert.False(field.Origin.IsNullable);
        Assert.Equal(optional, field.Carrier.IsNullable);
        Assert.Equal(
            optional
                ? typeof(DateTimeOffset?)
                : typeof(DateTimeOffset),
            field.Carrier.ClrType);

        Assert.Equal(field.Origin.Sentinel, field.Carrier.Sentinel);
        Assert.Equal(
            "bigint",
            field.Carrier.GetRelationalTypeMapping()
                .StoreType);

        Assert.Equal(stamp, codec.ConvertFromProvider(codec.ConvertToProvider(stamp)));
        Assert.Null(codec.ConvertFromProvider(null));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Equivalent names, property references and entity types cannot replace an actual occurrence.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("endpoint")]
    [InlineData("foreign-model")]
    public void ObservedLayout_ObservedLayout_RejectsClonedOrForeignSourceAndEndpointMetadata(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<LookupGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var source = variant switch
        {
            "source" => dependent.Rebind(context.Model),
            "foreign-model" => dependent.Rebind(
                context.GetService<IDesignTimeModel>()
                    .Model),
            _ => dependent,
        };

        var endpoint = variant is "endpoint"
            ? dependent.SourceKey!.Rebind(context.Model)
            : dependent.SourceKey!;

        // Act
        var failure = Record.Exception(() => GraphWorksetDescriptor.ObservedLayout(definition, source, endpoint));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Additional finite metadata does not add fields to an ordinary selected SQL projection.</summary>
    [Fact]
    public void CreateDbCommand_OrdinarySelectedAddressProjection_KeepsOnlyTheRequestedWireFields()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<LookupGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode);
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        var identity = fields.Single(field => field.Origin.Name == nameof(LookupNode.Id))
            .Carrier;

        var locator = fields.Single(field => field.Origin.Name == nameof(LookupNode.StorageId))
            .Carrier;

        var entityName = definition.Workset.AddressEntityName(source.Metadata.Name);
        var table = source.Metadata.GetTableName()!;
        var sql = $$"""
            SELECT 0 AS `Sequence`, {{
                string.Join(
                    ", ",
                    fields.Select(field =>
                        $$"""`{{field.Origin.GetColumnName()}}` AS `{{field.Carrier.Name}}`"""))
            }}
            FROM `{{table}}`
            """;

        var query = context
            .Set<Dictionary<string, object>>(entityName)
            .FromSqlRaw(sql)
            .Select(row => new
            {
                Id = EF.Property<Guid>(row, identity.Name),
                StorageId = EF.Property<long>(row, locator.Name),
            });

        // Act
        using var command = query.CreateDbCommand();
        var projection = command.CommandText[..command.CommandText.IndexOf("\nFROM", StringComparison.Ordinal)];

        // Assert
        Assert.Contains($$"""`{{identity.Name}}`""", projection, StringComparison.Ordinal);
        Assert.Contains($$"""`{{locator.Name}}`""", projection, StringComparison.Ordinal);
        Assert.All(
            fields.Where(field => field.Origin.Name is "AltA" or "AltB"),
            field =>
                Assert.DoesNotContain($$"""`{{field.Carrier.Name}}`""", projection, StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Generated binding reuses exact incoming tuples, facets, sentinels and query-only carriers.</summary>
    [Theory]
    [InlineData("lookup")]
    [InlineData("shared")]
    public async Task CompileAsync_GeneratedObservedLayout_PreservesOrdinaryMetadataAndAvoidsMigrationStorage(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, mode));
        var access = mode is "lookup"
            ? typeof(LookupGraph)
            : typeof(SharedGraph);

        var expected = GraphModelMapping.Get(ordinary.Model, access);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var actual = GraphModelMapping.Get(restored.Model, access);
        var dependent = actual.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var before = expected.Sources.Single(source => source.Path == dependent.Path);
        var layout = GraphWorksetDescriptor.ObservedLayout(actual, dependent, dependent.SourceKey!);
        var previous = GraphWorksetDescriptor.ObservedLayout(expected, before, before.SourceKey!);
        var migration = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(
                null,
                ordinary
                    .GetService<IDesignTimeModel>()
                    .Model
                    .GetRelationalModel());

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            ordinary.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value,
            restored.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value);

        Assert.Equal(previous.Fields.Select(FieldShape), layout.Fields.Select(FieldShape));
        Assert.Equal(previous.PrimaryKey, layout.PrimaryKey);
        Assert.Equal(previous.PrincipalKey, layout.PrincipalKey);
        Assert.Equal(previous.CanonicalKey, layout.CanonicalKey);
        Assert.DoesNotContain(
            migration.OfType<CreateTableOperation>(),
            operation => operation.Name.StartsWith("Doka.Graph.Workset", StringComparison.Ordinal));

        Assert.All(
            layout.Fields,
            field =>
            {
                Assert.Null(field.Carrier.DeclaringType.ContainingEntityType.GetTableName());
                Assert.Null(field.Carrier.DeclaringType.ContainingEntityType.GetViewName());
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Qualification fingerprints include promoted aliases before model publication.</summary>
    [Theory]
    [InlineData("alias")]
    [InlineData("missing")]
    public void GraphObservedRelationLayout_LateIncomingPrincipalCarrierDrift_IsRejectedBeforePublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            ConfigureLookup,
            conventions: conventions => conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                var name = GraphWorksetDescriptor.Name(typeof(LookupGraph).FullName!)
                    + ":Address:"
                    + GraphWorksetDescriptor.Name(typeof(LookupNode).FullName!);

                var carrier = model.FindEntityType(name)!;
                var property = carrier.FindProperty("P0")!;

                if (variant is "alias")
                {
                    property.SetColumnName("ForeignAlias");
                }
                else
                {
                    carrier.RemoveProperty(property);
                }
            })));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.ModelChangedAfterQualification, rejected.Reason);
        Assert.Contains("later convention", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>The existing compiled-model Address validator checks newly promoted fields too.</summary>
    [Theory]
    [InlineData("alias")]
    [InlineData("missing")]
    public async Task Get_GeneratedIncomingPrincipalFieldDrift_IsRejectedBeforeBinding(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(ConfigureLookup);
        var expected = OfflineModelFixture.Descriptor<LookupGraph>(ordinary);
        var principal = expected.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var field = GraphWorksetDescriptor
            .AddressFields(expected, principal)
            .Single(item => item.Origin.Name == nameof(LookupNode.AltA));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        var changedFiles = 0;

        if (variant is "missing")
        {
            var entityName = expected.Workset.AddressEntityName(principal.Metadata.Name);
            files = files.ToDictionary(
                file => file.Key,
                file =>
                {
                    if (!file.Value.Contains("\"" + entityName + "\"", StringComparison.Ordinal)
                        || !file.Value.Contains("\"" + field.Carrier.Name + "\"", StringComparison.Ordinal))
                    {
                        return file.Value;
                    }

                    changedFiles++;

                    return file.Value.Replace(
                        "\"" + field.Carrier.Name + "\"",
                        "\"MissingIncomingField\"",
                        StringComparison.Ordinal);
                });
        }

        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var runtime = restored.Model;

        if (variant is "alias")
        {
            var carrier = runtime.FindEntityType(expected.Workset.AddressEntityName(principal.Metadata.Name))!;
            ((RuntimeProperty)carrier.FindProperty(field.Carrier.Name)!).AddAnnotation(
                "Relational:ColumnName",
                "ForeignAlias");
        }

        // Act
        var failure = Record.Exception(() => GraphModelMapping.Get(runtime, typeof(LookupGraph)));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            variant is "missing"
                ? 1
                : 0,
            changedFiles);

        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("address carrier", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static IEnumerable<string> Origins(
        GraphObservedRelationLayout layout,
        IReadOnlyList<int> tuple
    ) => tuple.Select(index => layout.Fields[index].Origin.Name);

    private static object FieldShape(
        GraphWorksetDescriptor.AddressField field
    ) => (field.Origin.DeclaringType.Name, field.Origin.Name, field.Carrier.Name, field.Carrier.ClrType,
        field.Carrier.IsNullable, field.Carrier.Sentinel, field.Carrier.GetRelationalTypeMapping()
            .StoreType,
        field.Carrier.GetMaxLength(), field.Carrier.GetPrecision(), field.Carrier.GetScale(),
        field.Carrier.IsUnicode(), field.Carrier.IsFixedLength());

    private static void Configure(
        ModelBuilder model,
        string mode
    )
    {
        if (mode is "lookup")
        {
            ConfigureLookup(model);
        }
        else
        {
            ConfigureShared(model, optional: true);
        }
    }

    /// <summary>Declares real inherited alternate principal keys and a direct canonical target key.</summary>
    internal static void ConfigureLookup(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<LookupBase>()
            .ToTable("ObservedPrincipals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LookupBase>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LookupBase>()
            .HasDiscriminator<string>("Kind")
            .HasValue<LookupBase>("base")
            .HasValue<LookupNode>("node");

        model
            .Entity<LookupBase>()
            .Property(row => row.AltA)
            .HasMaxLength(24)
            .IsFixedLength()
            .IsUnicode(false);

        model
            .Entity<LookupBase>()
            .HasAlternateKey(row => new
            {
                row.AltB,
                row.AltA,
            });

        model
            .Entity<LookupBase>()
            .HasAlternateKey(row => row.Id);

        model
            .Entity<LookupEdge>()
            .ToTable("ObservedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LookupEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LookupEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.FromB,
                row.FromA,
            })
            .HasPrincipalKey(row => new
            {
                row.AltB,
                row.AltA,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LookupEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .HasPrincipalKey(row => row.Id)
            .OnDelete(DeleteBehavior.Restrict);

        var key = GraphKey.Components(
            (LookupKey value) => new
            {
                value.Kind,
                value.Id,
            },
            value => new LookupKey(value.Kind, value.Id));

        model.HasGraph<LookupGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<LookupNode>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = (byte)7,
                    row.Id,
                }));

            graph.Edges<LookupEdge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    private static void ConfigureAliases(
        ModelBuilder model
    )
    {
        model
            .Entity<AliasOwner>()
            .ToTable("ObservedAliases")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AliasNode>()
            .ToTable("ObservedAliases")
            .HasKey(row => row.StorageId);

        model
            .Entity<AliasOwner>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AliasNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AliasOwner>()
            .Property(row => row.Code)
            .HasColumnName("Code");

        model
            .Entity<AliasNode>()
            .Property(row => row.Code)
            .HasColumnName("Code");

        model
            .Entity<AliasOwner>()
            .Property(row => row.Alt)
            .HasColumnName("Alt");

        model
            .Entity<AliasNode>()
            .Property(row => row.Alt)
            .HasColumnName("Alt");

        model
            .Entity<AliasOwner>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<AliasNode>(row => row.StorageId);

        model
            .Entity<AliasOwner>()
            .Navigation(row => row.Detail)
            .IsRequired();

        model
            .Entity<AliasEdge>()
            .ToTable("ObservedAliasEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AliasEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AliasEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromAlt)
            .HasPrincipalKey(row => row.Alt)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<AliasEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToAlt)
            .HasPrincipalKey(row => row.Alt)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<AliasGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<AliasOwner>(node => node.HasNodeKey(row => row.Code));
            graph.HostNodes<AliasNode>(node => node.HasNodeKey(row => row.Code));
            graph.Edges<AliasEdge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    private static void ConfigureShared(
        ModelBuilder model,
        bool optional
    )
    {
        model
            .Entity<SharedOwner>()
            .ToTable("ObservedShared")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SharedNode>()
            .ToTable("ObservedShared")
            .HasKey(row => row.StorageId);

        model
            .Entity<SharedOwner>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SharedNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SharedOwner>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<SharedNode>(row => row.StorageId);

        model
            .Entity<SharedOwner>()
            .Navigation(row => row.Detail)
            .IsRequired(!optional);

        model
            .Entity<SharedNode>()
            .Property(row => row.When)
            .HasConversion(
                value => value.UtcTicks,
                value => new DateTimeOffset(value, TimeSpan.Zero))
            .HasColumnType("bigint")
            .HasSentinel(new DateTimeOffset(638600000000000000L, TimeSpan.Zero));

        model
            .Entity<SharedEdge>()
            .ToTable("ObservedSharedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SharedEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SharedEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromWhen)
            .HasPrincipalKey(row => row.When)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<SharedEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToWhen)
            .HasPrincipalKey(row => row.When)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<SharedGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<SharedNode>(node => node.HasNodeKey(row => row.Code));
            graph.Edges<SharedEdge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.ObservedRelation",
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

    /// <summary>Preserves a literal coordinate without inventing a principal source field.</summary>
    /// <param name="Kind">The fixed node kind.</param>
    /// <param name="Id">The logical node identity.</param>
    public readonly record struct LookupKey(
        byte Kind,
        Guid Id
    );

    /// <summary>Selects a literal canonical node key and real alternate navigation keys.</summary>
    public sealed class LookupGraph : GraphAccess<long, LookupKey, long> { }

    /// <summary>Declares inherited physical and alternate identities independently of canonical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class LookupBase
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the inherited canonical identity.</summary>
        public Guid Id { get; set; }

        /// <summary>Gets or sets the text alternate lookup coordinate.</summary>
        public string AltA { get; set; } = "";

        /// <summary>Gets or sets the first alternate lookup coordinate.</summary>
        public int AltB { get; set; }
    }

    /// <summary>Provides one selected TPH occurrence with unrelated Host payload.</summary>
    public sealed class LookupNode : LookupBase
    {
        /// <summary>Gets or sets unrelated Host data.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Uses different principal lookup tuples for the two endpoint occurrences.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LookupEdge
    {
        /// <summary>Gets or sets the physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the alternate source text coordinate.</summary>
        public string FromA { get; set; } = "";

        /// <summary>Gets or sets the first alternate source coordinate.</summary>
        public int FromB { get; set; }

        /// <summary>Gets or sets the direct canonical target identity.</summary>
        public Guid ToId { get; set; }

        /// <summary>Gets or sets the exact alternate-key source navigation.</summary>
        public LookupNode From { get; set; } = null!;

        /// <summary>Gets or sets the direct target navigation.</summary>
        public LookupNode To { get; set; } = null!;
    }

    /// <summary>Selects different source occurrences sharing the same actual table columns.</summary>
    public sealed class AliasGraph : GraphAccess<long, int, long> { }

    /// <summary>Owns the shared row and participates as one actual principal occurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasOwner
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical node coordinate.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the alternate lookup coordinate.</summary>
        public long Alt { get; set; }

        /// <summary>Gets or sets the required shared principal.</summary>
        public AliasNode Detail { get; set; } = null!;
    }

    /// <summary>Retains its own model origins for the same physical source columns.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasNode
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical node coordinate.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the alternate lookup coordinate.</summary>
        public long Alt { get; set; }
    }

    /// <summary>References distinct principal source occurrences of shared native columns.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasEdge
    {
        /// <summary>Gets or sets the physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the owner principal lookup.</summary>
        public long FromAlt { get; set; }

        /// <summary>Gets or sets the dependent principal lookup.</summary>
        public long ToAlt { get; set; }

        /// <summary>Gets or sets the owner principal navigation.</summary>
        public AliasOwner From { get; set; } = null!;

        /// <summary>Gets or sets the dependent principal navigation.</summary>
        public AliasNode To { get; set; } = null!;
    }

    /// <summary>Selects an optional shared-table principal through a converted incoming lookup key.</summary>
    public sealed class SharedGraph : GraphAccess<long, int, long> { }

    /// <summary>Owns the shared row independently of principal participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedOwner
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the optional principal.</summary>
        public SharedNode? Detail { get; set; }
    }

    /// <summary>Declares a required model lookup whose physical shared column can be nullable.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedNode
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the converted alternate lookup coordinate.</summary>
        public DateTimeOffset When { get; set; }
    }

    /// <summary>Declares actual incoming alternate-key relationships to a shared principal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedEdge
    {
        /// <summary>Gets or sets the physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the converted source lookup.</summary>
        public DateTimeOffset FromWhen { get; set; }

        /// <summary>Gets or sets the converted target lookup.</summary>
        public DateTimeOffset ToWhen { get; set; }

        /// <summary>Gets or sets the source navigation.</summary>
        public SharedNode From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation.</summary>
        public SharedNode To { get; set; } = null!;
    }
}
