namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphLiteralKeyComponentTests
{
    // WHY: The members define the enum's value domain; Graph validates reconstructed enum values with Enum.IsDefined.
    // ReSharper disable UnusedMember.Global
    public enum LiteralKind : byte { User, Group }

    // ReSharper restore UnusedMember.Global

    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices0 = [0];
    private static readonly int[] s_indices1 = [1];

    private static readonly string[] s_namesGraphAddress0OwnerAddress0OwnerAddress1 =
    [
        "GraphAddress0", "OwnerAddress0", "OwnerAddress1",
    ];

    private static readonly string[] s_namesKind = ["Kind"];

    [Fact]
    public void Descriptor_ReorderedLiteralComponents_DoNotExecuteKeyOrPartsConstructorBodiesDuringModelBinding()
    {
        // Arrange
        ConstructorKey.Calls = 0;
        ConstructorParts.Calls = 0;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<LiteralUser>()
                .ToTable("ConstructorUsers")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            var shape = GraphKey.Components(
                (ConstructorKey key) => new ConstructorParts(key.Id, key.Kind),
                parts => new ConstructorKey(parts.Kind, parts.Id));

            model.HasGraph<ConstructorGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(1L);

                graph.HostNodes<LiteralUser>(row => row.HasNodeKey(
                    shape,
                    value => new ConstructorParts(value.Id, 0)));
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ConstructorGraph>(context);
        var key = descriptor.Sources.Single()
            .Key!;

        var keyCalls = ConstructorKey.Calls;
        var partsCalls = ConstructorParts.Calls;

        // Assert
        Assert.Equal(0, keyCalls);
        Assert.Equal(0, partsCalls);
        Assert.Equal(
            s_indices0,
            key
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Index));

        Assert.Equal("Id", Assert.Single(key.Components[0].Path));
        Assert.Equal("Kind", Assert.Single(key.Components[1].Path));
        Assert.Equal((byte)0, key.Components[1].Literal!.Value);
        Assert.Null(context.Model.FindEntityType(typeof(LiteralUser))!.FindProperty("Kind"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_EnumLiterals_UseNativeScalarFactsAndFullPrivateProofAddresses(
        bool adjacency
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<LiteralUser>()
                .ToTable("EnumUsers")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            var shape = GraphKey.Components(
                (EnumKey key) => new
                {
                    key.Kind,
                    key.Id,
                },
                parts => new EnumKey(parts.Kind, parts.Id));

            model.HasGraph<EnumGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(1L);

                graph.HostNodes<LiteralUser>(row => row
                    .HasNodeKey(
                        shape,
                        value => new
                        {
                            Kind = LiteralKind.User,
                            value.Id,
                        })
                    .PrivateProofs(proof => proof
                        .Version()
                        .ToTable("EnumProof")));

                if (adjacency)
                {
                    graph.Adjacency(storage => storage.ToTables("EnumAdj"));
                }
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<EnumGraph>(context);
        var key = descriptor.Sources.Single()
            .Key!;

        var id = new Guid("00000000-0000-0000-0000-000000000042");
        var value = ((Func<LiteralUser, EnumKey>)key.Read!.Compile())(new LiteralUser { Id = id });
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var proof = design.FindEntityType(
            GraphConstraintReconciler.ProofEntityName(
                descriptor.Identity,
                descriptor.Sources.Single()
                    .Path))!;

        // Assert
        Assert.Equal(new EnumKey(LiteralKind.User, id), value);
        Assert.Equal(typeof(byte), key.Components[0].NativeValue!.ProviderClrType);
        Assert.Equal(
            s_indices1,
            key
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Index));

        Assert.Equal(
            s_namesGraphAddress0OwnerAddress0OwnerAddress1,
            proof.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(typeof(LiteralKind), proof.FindProperty("OwnerAddress0")!.ClrType);
        Assert.Contains(
            proof.GetCheckConstraints(),
            check =>
                check.Sql.Contains("OwnerAddress0", StringComparison.Ordinal)
                && check.Sql.Contains(" = 0", StringComparison.Ordinal));

        Assert.Null(context.Model.FindEntityType(typeof(LiteralUser))!.FindProperty("Kind"));
        Assert.Equal(adjacency, descriptor.Adjacency is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_LiteralAndExistingMemberOrShadowComponents_PreserveCanonicalPositions(
        bool shadow
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, shadow: shadow));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<LiteralGraph>(context);
        var user = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralUser));
        var group = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralGroup));
        var endpoint = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralUserGroup));
        var key = user.Key!;
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.Equal(2, key.Components.Count);
        Assert.Equal(s_namesKind, key.Components[0].Path);
        Assert.Equal((byte)0, key.Components[0].Literal!.Value);
        Assert.Equal((byte)1, group.Key!.Components[0].Literal!.Value);
        Assert.Null(key.Components[0].Property);
        var property = Assert.Single(key.Properties);
        Assert.Equal(
            s_indices1,
            key
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Index));

        Assert.Equal(
            shadow
                ? "PublicId"
                : "Id",
            property.Name);

        Assert.Null(user.Metadata.FindProperty("Kind"));
        Assert.Null(group.Metadata.FindProperty("Kind"));
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, endpoint.SourceKey!.BindingKind);
        Assert.Equal((byte)0, endpoint.SourceKey.Components[0].Literal!.Value);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(
            18,
            document
                .RootElement[1][0]
                .GetArrayLength());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Observes the existing coordinate before carrier selection resolves its actual provider mapping.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconcile_ExistingQueryLiteral_CoordinateReusesItsActualMappingBeforeEfPublishesTheCache(
        bool shadow
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(model, shadow: shadow);
        var convention = (IConventionModel)model.Model;
        var policies = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .ToArray();

        var mappings = context.GetService<ITypeMappingSource>();
        var definitions = GraphModelCompiler.Bind(convention, GraphDeclarationStore.Get(model.Model));

        // WHY: Reconcile creates these rows before selecting carriers. Observe that exact
        // boundary; an appended finalizing probe runs after property-aware lookup can publish its cache.
        GraphWorksetModelConvention.Apply(convention, definitions, mappings);
        var node = convention.FindEntityType(
            GraphWorksetDescriptor.Name(
                definitions.Single()
                    .Identity)
            + ":Node")!;

        var property = node.FindProperty("K0")!;
        var hadPublishedMapping = property.FindTypeMapping() is not null;

        // Act
        GraphModelCompiler.Reconcile(convention, policies, mappings);
        var descriptor = GraphModelCompiler
            .Capture(convention, policies, mappings)
            .Single();

        var mapping = (RelationalTypeMapping)mappings.FindMapping((IProperty)property)!;
        var literal = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralUser))
            .Key!.Components[0].NativeValue!;

        // Assert
        Assert.False(hadPublishedMapping);
        Assert.Equal(literal.ColumnType, mapping.StoreType);
        Assert.Equal(literal.ProviderClrType, mapping.Converter?.ProviderClrType ?? mapping.ClrType);
        Assert.Null(mapping.Converter);
        Assert.Null(literal.Converter);
        Assert.Empty(descriptor.Workset.LiteralCarriers);
        Assert.Null(descriptor.StorageShape);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("closure")]
    [InlineData("getter")]
    [InlineData("method")]
    [InlineData("null")]
    [InlineData("conversion")]
    public void Create_SourceLiteralGrammar_RejectsExecutableOrNullableIdentityParts(
        string variant
    )
    {
        // Arrange
        var shape = GraphKey.Components(
            (LiteralKey key) => new
            {
                key.Kind,
                key.Id,
            },
            parts => new LiteralKey(parts.Kind, parts.Id));

        // WHY: This negative case requires a closure member; a constant would test a different accepted shape.
        // ReSharper disable once ConvertToConstant.Local
        var captured = (byte)0;
        var getter = new LiteralGetter();

        // Act
        var error = Record.Exception(() =>
        {
            switch (variant)
            {
                case "closure":
                    _ = GraphComponentSelection.Create<LiteralUser, LiteralKey, LiteralParts>(
                        PartsShape(),
                        row => new LiteralParts(captured, row.Id));

                    break;
                case "getter":
                    _ = GraphComponentSelection.Create(
                        PartsShape(),
                        (LiteralUser row) => new LiteralParts(getter.Kind, row.Id));

                    break;
                case "method":
                    _ = GraphComponentSelection.Create(
                        PartsShape(),
                        (LiteralUser row) => new LiteralParts(getter.Read(), row.Id));

                    break;
                case "null":
                    _ = GraphKeyExpressionShape.ProjectionMapped(
                        Expression.Constant(null, typeof(string)),
                        Expression.Parameter(typeof(LiteralUser), "row"));

                    break;
                case "conversion":
                    var parameter = Expression.Parameter(typeof(LiteralUser), "row");
                    _ = GraphKeyExpressionShape.ProjectionMapped(
                        Expression.Convert(Expression.Constant(0), typeof(byte)),
                        parameter);

                    break;
            }
        });

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(0, getter.Calls);
        Assert.NotNull(shape);
    }

    [Fact]
    public void Projection_Canonical_SplitRemainsStrictWhenASourceComponentCanBeLiteral()
    {
        // Arrange
        var parameter = Expression.Parameter(typeof(LiteralUser), "row");

        // Act
        var error = Record.Exception(() => GraphKeyExpressionShape.Projection(Expression.Constant((byte)0), parameter));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void EquivalentTo_DifferentSourceLiterals_AreConflictingDeclarations()
    {
        // Arrange
        var first = new GraphLiteralSelection(typeof(LiteralUser), new GraphConstantValue(typeof(byte), (byte)0));
        var second = new GraphLiteralSelection(typeof(LiteralUser), new GraphConstantValue(typeof(byte), (byte)1));

        // Act
        var equal = first.EquivalentTo(second);

        // Assert
        Assert.False(equal);
    }

    internal static void Configure(
        ModelBuilder model,
        bool adjacency = false,
        bool compactNodes = false,
        bool compactOriginals = false,
        bool shadow = false,
        bool installed = false
    )
    {
        model
            .Entity<LiteralScope>()
            .ToTable("LiteralScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
            });

        model
            .Entity<LiteralUser>()
            .ToTable("LiteralUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralGroup>()
            .ToTable("LiteralGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralUser>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LiteralGroup>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LiteralUserGroup>()
            .ToTable("LiteralUserGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralGroupGroup>()
            .ToTable("LiteralGroupGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralUserGroup>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralUserGroup>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralGroupGroup>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralGroupGroup>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        if (shadow)
        {
            model
                .Entity<LiteralUser>()
                .Ignore(row => row.Id);

            model
                .Entity<LiteralUser>()
                .Property<Guid>("PublicId")
                .IsRequired();
        }

        var scope = GraphKey.Components(
            (LiteralScopeKey key) => new
            {
                key.Tenant,
                key.Source,
            },
            parts => new LiteralScopeKey(parts.Tenant, parts.Source));

        var node = GraphKey.Components(
            (LiteralKey key) => new
            {
                key.Kind,
                key.Id,
            },
            parts => new LiteralKey(parts.Kind, parts.Id));

        model.HasGraph<LiteralGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LiteralScope>(row => row.HasGraphKey(
                scope,
                value => new
                {
                    value.Tenant,
                    value.Source,
                }));

            graph.HostNodes<LiteralUser>(row =>
            {
                row.HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    });

                if (shadow)
                {
                    row.HasNodeKey(
                        node,
                        value => new
                        {
                            Kind = (byte)0,
                            Id = EF.Property<Guid>(value, "PublicId"),
                        });
                }
                else
                {
                    row.HasNodeKey(
                        node,
                        value => new
                        {
                            Kind = (byte)0,
                            value.Id,
                        });
                }

                row.WhereSource(value => value.Enabled);
            });

            graph.HostNodes<LiteralGroup>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    })
                .HasNodeKey(
                    node,
                    value => new
                    {
                        Kind = (byte)1,
                        value.Id,
                    })
                .WhereSource(value => value.Enabled));

            graph.Edges<LiteralUserGroup>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    })
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            graph.Edges<LiteralGroupGroup>(row => row
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Source,
                    })
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            if (installed)
            {
                graph.UseInstalledWorksets("LiteralWork");
            }

            if (adjacency)
            {
                graph.Adjacency(storage =>
                {
                    storage.ToTables("LiteralAdj");

                    if (compactNodes)
                    {
                        storage.CompactNodeReferences();
                    }

                    if (compactOriginals)
                    {
                        storage.CompactOriginalReferences();
                    }
                });
            }
        });
    }

    private static GraphKeyShape<LiteralKey, LiteralParts> PartsShape() => GraphKey.Components(
        (LiteralKey key) => new LiteralParts(key.Kind, key.Id),
        parts => new LiteralKey(parts.Kind, parts.Id));

    public readonly record struct LiteralScopeKey(
        long Tenant,
        long Source
    );

    public readonly record struct LiteralKey(
        byte Kind,
        Guid Id
    );

    public readonly record struct EnumKey(
        LiteralKind Kind,
        Guid Id
    );

    public sealed class EnumGraph : GraphAccess<long, EnumKey>;

    public sealed class ConstructorGraph : GraphAccess<long, ConstructorKey>;

    public sealed class ConstructorKey
    {
        public ConstructorKey(
            byte kind,
            Guid id
        )
        {
            Calls++;
            Kind = kind;
            Id = id;
        }

        public static int Calls { get; set; }
        public byte Kind { get; }
        public Guid Id { get; }
    }

    public sealed class ConstructorParts
    {
        public ConstructorParts(
            Guid id,
            byte kind
        )
        {
            Calls++;
            Id = id;
            Kind = kind;
        }

        public static int Calls { get; set; }
        public Guid Id { get; }
        public byte Kind { get; }
    }

    public sealed record LiteralParts(
        byte Kind,
        Guid Id
    );

    public sealed class LiteralGraph : GraphAccess<LiteralScopeKey, LiteralKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralScope
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUser
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroup
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUserGroup
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralUser From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroupGroup
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralGroup From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    private sealed class LiteralGetter
    {
        internal int Calls { get; private set; }

        internal byte Kind
        {
            get
            {
                Calls++;
                return 0;
            }
        }

        internal byte Read()
        {
            Calls++;
            return 0;
        }
    }
}
