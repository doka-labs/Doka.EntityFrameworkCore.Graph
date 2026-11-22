namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphAdjacencyModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices1And2 = [1, 2];
    private static readonly string[] s_namesGraphIdStorageId = ["GraphId", "StorageId"];

    [Theory]
    [InlineData("index")]
    [InlineData("column")]
    [InlineData("check")]
    [InlineData("relationship")]
    public void Descriptor_UnconsumedHostPayload_ChangesPreserveTheCompleteStorageDocument(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("StableAdj")));
        });

        using var changed = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("StableAdj")));

            if (variant == "index")
            {
                model
                    .Entity<BasicEdge>()
                    .HasIndex(row => row.Note, "HostPayload");
            }
            else if (variant == "column")
            {
                model
                    .Entity<BasicEdge>()
                    .Property(row => row.Note)
                    .HasColumnName("HostCaption");
            }
            else if (variant == "check")
            {
                model
                    .Entity<BasicEdge>()
                    .ToTable(
                        "BasicEdges",
                        table =>
                            table.HasCheckConstraint("HostPayloadOnly", "Note IS NULL OR CHAR_LENGTH(Note) <= 200"));
            }
            else
            {
                model
                    .Entity<PayloadOwner>()
                    .ToTable("HostPayloadOwners")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<BasicEdge>()
                    .Property<long?>("HostPayloadOwnerId");

                model
                    .Entity<BasicEdge>()
                    .HasOne<PayloadOwner>()
                    .WithMany()
                    .HasForeignKey("HostPayloadOwnerId")
                    .OnDelete(DeleteBehavior.Restrict);
            }
        });

        // Act
        var first = OfflineModelFixture.Descriptor<BasicGraph>(baseline)
            .StorageShape!;

        var second = OfflineModelFixture.Descriptor<BasicGraph>(changed)
            .StorageShape!;

        var host = changed
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(BasicEdge))!;

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(
            variant == "index",
            host
                .GetIndexes()
                .Any(index => index.Name == "HostPayload"));

        Assert.Equal(
            variant == "column"
                ? "HostCaption"
                : "Note",
            host.FindProperty("Note")!.GetColumnName());

        Assert.Equal(
            variant == "check",
            host
                .GetCheckConstraints()
                .Any(check => check.ModelName == "HostPayloadOnly"));

        Assert.Equal(
            variant == "relationship",
            host
                .GetForeignKeys()
                .Any(key =>
                    key.PrincipalEntityType.ClrType == typeof(PayloadOwner)));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("blank")]
    [InlineData("missing")]
    public void Plan_MissingNative_CheckRenderingRejectsAfterARealPolicyPlanBaseline(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("Checked")));
        var native = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var definition = GraphModelCompiler
            .Bind(
                (IConventionModel)model.Model,
                GraphDeclarationStore.Get(model.Model))
            .Single();

        GraphAdjacencyModelConvention.Apply((IConventionModel)model.Model, [definition], native);
        native.Qualify(definition);
        var baseline = GraphIndexPlanner.Plan(definition, native);
        var missing = new MissingChecksPolicy(native, variant);

        // Act
        var error = Record.Exception(() => GraphIndexPlanner.Plan(definition, missing));

        // Assert
        Assert.NotEmpty(baseline.AdjacencyChecks!);
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_OrdinaryOpaqueTimeConversion_HasSymbolicShape()
    {
        // Arrange
        var offset = TimeSpan.FromHours(3);
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph
                .Adjacency(storage => storage.ToTables("Opaque"))
                .Time(time => time.UseInputConverter(value => DateTime.SpecifyKind(value - offset, DateTimeKind.Utc))));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var actual = descriptor.TimePolicy!.ToUtc(new DateTime(2026, 1, 1, 12, 0, 0));
        var document = descriptor.StorageShape!.Document;

        // Assert
        Assert.Equal(
            new DateTime(
                2026,
                1,
                1,
                9,
                0,
                0,
                DateTimeKind.Utc),
            actual);

        Assert.Contains("opaque-delegate", document, StringComparison.Ordinal);
        Assert.DoesNotContain("RuntimeHelpers", document, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Read_OpaqueTimeConversion_KeepsCompiledQualificationExplicit()
    {
        // Arrange
        var offset = TimeSpan.FromHours(3);

        // WHY: A separate closure keeps the converter from sharing the later assertion's captured DbContext.
        var converter = OffsetConverter(offset);
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph
                .Adjacency(storage => storage.ToTables("Opaque"))
                .Time(time => time.UseInputConverter(converter)));
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => GraphCompiledModelBindings.Read(context.Model, typeof(BasicGraph)));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.CompiledProfileUnsupported,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Func<DateTime, DateTime> OffsetConverter(
        TimeSpan offset
    ) => value => DateTime.SpecifyKind(value - offset, DateTimeKind.Utc);

    [Fact]
    public void Descriptor_Host_FilterShapePreservesExpressionStructureWithoutCurrentContextOrTenantValues()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = TenantContext(fixture, 123456789);
        using var second = TenantContext(fixture, 987654321);

        // Act
        var left = OfflineModelFixture.Descriptor<BasicGraph>(first)
            .StorageShape!;

        var right = OfflineModelFixture.Descriptor<BasicGraph>(second)
            .StorageShape!;

        // Assert
        Assert.Equal(left, right);
        Assert.Contains("TenantId", left.Document, StringComparison.Ordinal);
        Assert.Contains("opaque-value", left.Document, StringComparison.Ordinal);
        Assert.DoesNotContain("123456789", left.Document, StringComparison.Ordinal);
        Assert.DoesNotContain("987654321", left.Document, StringComparison.Ordinal);
    }

    private static MappingContext TenantContext(
        OfflineModelFixture fixture,
        long tenant
    )
    {
        MappingContext? owner = null;
        var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("TenantSymbol")));
            model
                .Entity<BasicNode>()

                // WHY: The filter deliberately observes the initialized context owner after model declaration, not
                // its initial null.
                // ReSharper disable once AccessToModifiedClosure
                .HasQueryFilter(row => row.TenantId == owner!.TenantId);
        });

        owner = context;
        context.TenantId = tenant;

        return context;
    }

    [Fact]
    public void Descriptor_HostPayloadProjection_NeverCreatesAnAdditionalEndpointParticipationPrincipal()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureScim(model);
            model.HasGraph<ScimGraph>(graph => graph.Adjacency(storage => storage.ToTables("PayloadAdj")));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ScimGraph>(context);
        var endpoints = descriptor.Adjacency!.Endpoints;

        // Assert
        Assert.All(endpoints, endpoint => Assert.Equal(typeof(ResourceRow).FullName, endpoint.PrincipalEntityName));
        Assert.DoesNotContain(
            endpoints,
            endpoint => endpoint.PrincipalEntityName == typeof(ScimUser).FullName
                || endpoint.PrincipalEntityName == typeof(ScimGroup).FullName);

        Assert.Equal(
            2,
            descriptor
                .Sources
                .Single(source => source.Metadata.ClrType == typeof(ResourceRow))
                .Roles
                .Count(role => role.Kind is GraphRoleKind.EntityProjection && role.NavigationName is not null));
    }

    [Theory]
    [InlineData("same", true)]
    [InlineData("column", false)]
    [InlineData("converter", false)]
    [InlineData("collation", false)]
    public void Descriptor_StorageDocument_IsDeterministicAndChangesWithConsumedNativeRepresentation(
        string variant,
        bool equal
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(model, adjacency: true));
        using var changed = fixture.Create(model =>
        {
            GraphLiteralKeyComponentTests.Configure(model, adjacency: true);

            if (variant == "column")
            {
                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralUser>()
                    .Property(row => row.Id)
                    .HasColumnName("NativeUserIdentifier");
            }

            if (variant is "converter" or "collation")
            {
                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralUser>()
                    .Property(row => row.Id)
                    .HasConversion<string>()
                    .HasMaxLength(36);

                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralGroup>()
                    .Property(row => row.Id)
                    .HasConversion<string>()
                    .HasMaxLength(36);
            }

            if (variant == "collation")
            {
                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralUser>()
                    .Property(row => row.Id)
                    .UseCollation("ascii_bin");

                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralGroup>()
                    .Property(row => row.Id)
                    .UseCollation("ascii_bin");
            }
        });

        // Act
        var first = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(baseline)
            .StorageShape!;

        var second = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(changed)
            .StorageShape!;

        // Assert
        Assert.Equal(equal, first.Document == second.Document);
        Assert.Equal(equal, first.DigestHex == second.DigestHex);
        Assert.DoesNotContain("RuntimeHelpers", first.Document, StringComparison.Ordinal);
        Assert.DoesNotContain("TargetMode", first.Document, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_ExistingNarrowNodeAndOriginalPrincipals_AreReusedWithoutMappingTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage
                .ToTables("Narrow")
                .CompactNodeReferences()
                .CompactOriginalReferences()));
        });

        // Act
        var adjacency = OfflineModelFixture.Descriptor<BasicGraph>(context)
            .Adjacency!;

        // Assert
        Assert.Equal(3, adjacency.Tables.Count);
        Assert.DoesNotContain(
            adjacency.Tables,
            table => table.Role is GraphAdjacencyTableRole.CompactNode
                or GraphAdjacencyTableRole.CompactOriginal);

        Assert.All(
            adjacency.Endpoints,
            endpoint => Assert.Equal(
                s_namesGraphIdStorageId,
                endpoint.PrincipalTuple.Select(property => property.Name)));
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 4)]
    [InlineData(true, false, 4)]
    [InlineData(true, true, 5)]
    public void Descriptor_ExplicitLayouts_PublishOnlySelectedTablesAndFullNativeDecoder(
        bool compactNodes,
        bool compactOriginals,
        int tableCount
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compactNodes,
            compactOriginals: compactOriginals));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(context);
        var adjacency = descriptor.Adjacency;
        var shape = descriptor.StorageShape;
        var native = descriptor.NativeFacts!;

        // Assert
        Assert.NotNull(adjacency);
        Assert.Equal(tableCount, adjacency.Tables.Count);
        Assert.Equal(compactNodes, adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode));
        Assert.Equal(
            compactOriginals,
            adjacency.Tables.Any(table =>
                table.Role is GraphAdjacencyTableRole.CompactOriginal));

        Assert.Equal(s_indices1And2, adjacency.Originals.Select(original => original.Slot));
        Assert.Equal(
            2,
            adjacency
                .Endpoints
                .Select(endpoint => endpoint.Slot)
                .Distinct()
                .Count());

        Assert.All(
            adjacency.Endpoints,
            endpoint =>
            {
                Assert.Equal(2, endpoint.CanonicalKey.Components.Count);
                Assert.Equal(4, endpoint.PrincipalTuple.Count);
                Assert.Equal(endpoint.PrincipalTuple.Count, endpoint.WitnessTuple.Count);
                Assert.Equal(typeof(byte), endpoint.CanonicalKey.Components[0].ClrType);
                Assert.Null(endpoint.CanonicalKey.Components[0].Property);
            });

        Assert.NotNull(shape);
        Assert.Equal(GraphManifest.StorageFormat, shape.Format);
        Assert.Equal(
            adjacency.Checks.Select(check => check.EntityName),
            descriptor.StorageChecks.Select(check => check.EntityName));

        Assert.All(
            adjacency.Checks,
            check => Assert.Equal(
                check.Sql,
                descriptor.StorageChecks.Single(captured => captured.EntityName == check.EntityName)
                    .Sql));

        Assert.Equal(64, shape.DigestHex.Length);
        Assert.Equal(
            Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(shape.Document))),
            shape.DigestHex);

        Assert.All(
            adjacency.Tables,
            table => Assert.Contains(
                native.Properties,
                property => property.EntityName == table.EntityName));

        Assert.DoesNotContain(
            context
                .Model
                .GetEntityTypes()
                .SelectMany(entity => entity.GetProperties()),
            property => property.Name is "StoreEpoch" or "TargetMode");

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_OmittedAdjacency_RetainsCurrentManifestAndNoPersistentDerivedTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            // WHY: Removing generated identities keeps this profile free of optional retained storage.
            model
                .Entity<BasicNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<BasicEdge>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        using var manifest = JsonDocument.Parse(
            (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!);

        var tagged = context
            .Model
            .GetEntityTypes()
            .Where(entity =>
                entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is not null)
            .ToArray();

        // Assert
        Assert.Null(descriptor.Adjacency);
        Assert.Null(descriptor.StorageShape);
        Assert.Empty(tagged);
        Assert.Equal(
            GraphManifest.Version,
            manifest
                .RootElement[0]
                .GetInt32());

        Assert.Equal(
            18,
            manifest
                .RootElement[1][0]
                .GetArrayLength());
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("retain")]
    [InlineData("repeat")]
    public void Descriptor_CallbackPublication_IsAtomicAndRetainedBuilderCannotChangeTheSelection(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? callbackError = null;
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph =>
            {
                GraphAdjacencyBuilder? retained = null;
                graph.Adjacency(storage =>
                {
                    storage.ToTables("AtomicAdj");
                    retained = storage;
                });

                if (variant == "throw")
                {
                    callbackError = Record.Exception(() => graph.Adjacency(storage =>
                    {
                        storage.CompactNodeReferences();
                        throw new InvalidOperationException("callback failed");
                    }));
                }
                else if (variant == "retain")
                {
                    retained!.CompactOriginalReferences();
                }
                else
                {
                    graph.Adjacency(storage => storage.ToTables("AtomicAdj"));
                }
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var selected = descriptor.Adjacency!.Declaration;

        // Assert
        Assert.Equal("AtomicAdj", selected.TablePrefix);
        Assert.False(selected.CompactNodes);
        Assert.False(selected.CompactOriginals);
        Assert.Equal(variant == "throw", callbackError is InvalidOperationException);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("conflict")]
    [InlineData("collision")]
    public void GraphAdjacencyModel_IncompleteOrForeignOwnedAdjacencyAddresses_RejectBeforePublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            if (variant == "collision")
            {
                model
                    .Entity<ForeignOwner>()
                    .ToTable("FirstScope")
                    .HasKey(row => row.Id);
            }

            model.HasGraph<BasicGraph>(graph =>
            {
                if (variant == "missing")
                {
                    graph.Adjacency(storage => storage.CompactNodeReferences());
                }
                else
                {
                    graph.Adjacency(storage => storage.ToTables("First"));

                    if (variant == "conflict")
                    {
                        graph.Adjacency(storage => storage.ToTables("Second"));
                    }
                }
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = context.Model);

        // Assert
        if (variant == "conflict")
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.IsType<GraphMappingException>(error);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private sealed class MissingChecksPolicy : IGraphProviderModelPolicy
    {
        private readonly IGraphProviderModelPolicy _native;
        private readonly string _variant;

        public MissingChecksPolicy(
            IGraphProviderModelPolicy native,
            string variant
        )
        {
            _native = native;
            _variant = variant;
        }

        public string ProviderName => _native.ProviderName;

        public void AddFinalizingConvention(
            ConventionSet conventions,
            IModelFinalizingConvention convention
        ) => _native.AddFinalizingConvention(conventions, convention);

        public void Qualify(
            GraphBoundDefinition definition
        ) => _native.Qualify(definition);

        /// <inheritdoc />
        public bool CanCreateOptionalIndex(
            IReadOnlyList<IConventionProperty> properties
        ) => _native.CanCreateOptionalIndex(properties);

        public GraphProviderModelFacts Capture(
            GraphBoundDefinition definition
        ) => _native.Capture(definition);

        public GraphNativeValueFacts CaptureFixedAddress(
            IConventionProperty property
        ) => _native.CaptureFixedAddress(property);

        public GraphNativeValueFacts CaptureLiteral(
            GraphConstantValue literal
        ) => _native.CaptureLiteral(literal);

        public bool IsServerIdentity(
            IConventionProperty property
        ) => _native.IsServerIdentity(property);

        public GraphNativeValueFacts CaptureAddressFamily(
            IReadOnlyList<GraphBoundKeyComponent> members
        ) => _native.CaptureAddressFamily(members);

        public string ComponentLiteralCheckSql(
            IConventionEntityType entity,
            IConventionProperty property,
            GraphConstantValue literal
        ) => _native.ComponentLiteralCheckSql(entity, property, literal);

        public string? OwnerKindCheckSql(
            IConventionEntityType entity,
            IConventionProperty property,
            GraphKind kind
        ) => _native.OwnerKindCheckSql(entity, property, kind);

        public bool OwnerKindColumnsMatch(
            IConventionProperty owner,
            IConventionProperty principal,
            GraphConstantValue directed,
            GraphConstantValue undirected
        ) => _native.OwnerKindColumnsMatch(owner, principal, directed, undirected);

        public string Fingerprint(
            GraphModelDescriptor descriptor
        ) => _native.Fingerprint(descriptor);

        public IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
            GraphBoundAdjacency adjacency
        )
        {
            var checks = _native.AdjacencyChecks(adjacency);

            return _variant switch
            {
                "empty" => [],
                "missing" => checks
                    .Skip(1)
                    .ToArray(),
                _ => checks
                    .Select((check, index) => index == 0
                        ? check with { Sql = string.Empty }
                        : check)
                    .ToArray(),
            };
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ForeignOwner
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PayloadOwner
    {
        public long Id { get; set; }
    }
}
