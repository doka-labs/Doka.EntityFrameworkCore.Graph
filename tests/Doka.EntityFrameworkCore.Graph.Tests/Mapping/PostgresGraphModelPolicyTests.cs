namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies PostgreSQL graph instants, address families and index access methods.</summary>
public sealed class PostgresGraphModelPolicyTests
{
    // WHY: This finite operator-class input is only read; reuse its array across cases.
    private static readonly string[] s_int8Operators = ["int8_ops", "int8_ops", "int8_ops", "int8_ops"];

    /// <summary>Only a DateTime timestamp of precision six or default precision qualifies a graph instant.</summary>
    [Theory]
    [InlineData("timestamp with time zone", false, true)]
    [InlineData("timestamp without time zone", false, true)]
    [InlineData("timestamp(6) with time zone", false, true)]
    [InlineData("timestamp(3) with time zone", false, false)]
    [InlineData("date", false, false)]
    [InlineData(null, true, false)]
    public void Model_RouteValidityInstants_RequirePostgresMicrosecondTimestamps(
        string? columnType,
        bool stringCodec,
        bool accepted
    )
    {
        // Arrange
        using var context = CreateContext(
            MappingDefinitions.ConfigureRoutes,
            conventions =>
            {
                var instants = conventions.Properties<DateTime>();

                if (columnType is not null)
                {
                    instants.HaveColumnType(columnType);
                }

                if (stringCodec)
                {
                    instants.HaveConversion<DateTimeToStringConverter>();
                }
            });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        if (accepted)
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Contains(
                "PostgreSQL timestamp precision six",
                Assert.IsType<GraphMappingException>(failure)
                    .Message,
                StringComparison.Ordinal);
        }
    }

    /// <summary>A B-tree over plain columns proves the ordered tuple; other methods and options do not.</summary>
    [Theory]
    [InlineData(null, null, true)]
    [InlineData("Npgsql:IndexMethod", "btree", true)]
    [InlineData("Npgsql:IndexMethod", "hash", false)]
    [InlineData("Npgsql:IndexOperators", "operators", false)]
    [InlineData("Npgsql:IndexExpression", "expression", false)]
    public void Descriptor_HostEdgeIndex_IsQualifiedOnlyAsAPlainBTree(
        string? annotation,
        string? value,
        bool qualified
    )
    {
        // Arrange
        using var context = CreateContext(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            var index = model
                .Entity<BasicEdge>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.FromId,
                        row.ToId,
                        row.StorageId,
                    },
                    "HostForward")
                .HasDatabaseName("HostForward");

            switch (value)
            {
                case "operators":
                    index.HasAnnotation(annotation!, s_int8Operators);
                    break;
                case "expression":
                    index.HasAnnotation(annotation!, "(\"FromId\" + 0)");
                    break;
                case not null:
                    index.HasAnnotation(annotation!, value);
                    break;
            }

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        var facts = Assert.Single(descriptor.NativeFacts!.Indexes, index => index.Name == "HostForward");
        Assert.Equal(qualified, facts.SupportsLeftPrefix);
        Assert.Equal(!qualified, facts.HasUnsupportedOptions);
    }

    /// <summary>
    /// Character and numeric families widen to one common native domain; Npgsql spells decimal as numeric.
    /// </summary>
    [Theory]
    [InlineData("varchar(10)", "varchar(20)", "varchar(20)")]
    [InlineData("character varying(10)", "character varying(20)", "character varying(20)")]
    [InlineData("varchar(10)", "varchar", "text")]
    [InlineData("numeric(10,2)", "numeric(8,4)", "numeric(12,4)")]
    [InlineData("numeric(10,2)", "numeric", "numeric")]
    [InlineData("decimal(5,1)", "decimal(6,3)", "numeric(7,3)")]
    [InlineData("uuid", "uuid", "uuid")]
    public void CaptureAddressFamily_CompatibleColumns_JoinToOneNativeDomain(
        string first,
        string second,
        string expected
    )
    {
        // Arrange
        var (policy, members) = CreateFamily(first, second);

        // Act
        var facts = policy.CaptureAddressFamily(members);

        // Assert
        Assert.Equal(expected, facts.Mapping!.StoreType);
    }

    /// <summary>Fixed-width character columns of different widths have no common equality domain.</summary>
    [Fact]
    public void CaptureAddressFamily_DifferentFixedCharacterWidths_IsRejected()
    {
        // Arrange
        var (policy, members) = CreateFamily("character(5)", "character(10)");

        // Act
        var failure = Record.Exception(() => policy.CaptureAddressFamily(members));

        // Assert
        Assert.Contains(
            "compatible complete scalar domains",
            Assert.IsType<GraphMappingException>(failure)
                .Message,
            StringComparison.Ordinal);
    }

    private static MappingContext CreateContext(
        Action<ModelBuilder> configuration,
        Action<ModelConfigurationBuilder>? conventions = null
    ) => new(
        new DbContextOptionsBuilder<MappingContext>()
            .UseNpgsql("Host=127.0.0.1;Database=GraphAcceptance", provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>()
            .Options)
    {
        Configuration = configuration,
        ConventionConfiguration = conventions,
    };

    private static (PostgresGraphModelPolicy Policy, GraphBoundKeyComponent[] Members) CreateFamily(
        string first,
        string second
    )
    {
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseNpgsql("Host=127.0.0.1;Database=GraphAcceptance")
                .Options);

        var policy = new PostgresGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var model = new ModelBuilder(NpgsqlConventionSetBuilder.Build());
        var clrType = first switch
        {
            "uuid" => typeof(Guid),
            _ when first.StartsWith("numeric", StringComparison.Ordinal)
                || first.StartsWith("decimal", StringComparison.Ordinal) => typeof(decimal),
            _ => typeof(string),
        };

        var entity = model.Entity<FamilyRow>();
        entity
            .Property(clrType, "First")
            .HasColumnType(first);

        entity
            .Property(clrType, "Second")
            .HasColumnType(second);

        var metadata = (IConventionEntityType)model.Model.FindEntityType(typeof(FamilyRow))!;

        return (policy,
        [
            new GraphBoundKeyComponent(0, ["First"], clrType, metadata.FindProperty("First")!, null),
            new GraphBoundKeyComponent(1, ["Second"], clrType, metadata.FindProperty("Second")!, null),
        ]);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FamilyRow
    {
        public long Id { get; set; }
    }
}
