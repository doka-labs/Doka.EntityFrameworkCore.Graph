namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies SQLite ROWID identities and graph instant mappings.</summary>
public sealed class SqliteGraphModelPolicyTests
{
    /// <summary>Only an exact DateTime TEXT mapping qualifies a SQLite graph instant without a ticks codec.</summary>
    [Theory]
    [InlineData("TEXT", false, true)]
    [InlineData(null, false, false)]
    [InlineData("TEXT", true, false)]
    public void Model_RouteValidityInstants_RequireSqliteDateTimeText(
        string? columnType,
        bool stringCodec,
        bool accepted
    )
    {
        // Arrange
        using var context = new MappingContext(
            new DbContextOptionsBuilder<MappingContext>()
                .UseSqlite("Data Source=:memory:", provider => provider.UseGraphs())
                .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>()
                .Options)
        {
            Configuration = MappingDefinitions.ConfigureRoutes,
            ConventionConfiguration = conventions =>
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
            },
        };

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
                "exact DateTime TEXT mapping",
                Assert.IsType<GraphMappingException>(failure)
                    .Message,
                StringComparison.Ordinal);
        }
    }

    /// <summary>A sole INTEGER key generated on add is SQLite's ROWID alias.</summary>
    [Fact]
    public void IsServerIdentity_SoleGeneratedIntegerKey_IsTheRowIdAlias()
    {
        // Arrange
        var (policy, model) = Create();
        model
            .Entity<IdentityRow>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        // Act
        var identity = policy.IsServerIdentity(Property<IdentityRow>(model, nameof(IdentityRow.Id)));

        // Assert
        Assert.True(identity);
    }

    /// <summary>Generated keys outside SQLite's single INTEGER ROWID alias are not server identities.</summary>
    [Theory]
    [InlineData("composite")]
    [InlineData("guid")]
    [InlineData("bigint")]
    [InlineData("never")]
    public void IsServerIdentity_KeyOutsideTheRowIdAlias_IsNotAServerIdentity(
        string shape
    )
    {
        // Arrange
        var (policy, model) = Create();
        IConventionProperty property;

        switch (shape)
        {
            case "composite":
                model
                    .Entity<CompositeRow>()
                    .HasKey(row => new
                    {
                        row.Id,
                        row.Part,
                    });

                model
                    .Entity<CompositeRow>()
                    .Property(row => row.Id)
                    .ValueGeneratedOnAdd();

                property = Property<CompositeRow>(model, nameof(CompositeRow.Id));

                break;
            case "guid":
                model
                    .Entity<GuidRow>()
                    .Property(row => row.Id)
                    .ValueGeneratedOnAdd();

                property = Property<GuidRow>(model, nameof(GuidRow.Id));

                break;
            case "bigint":
                model
                    .Entity<IdentityRow>()
                    .Property(row => row.Id)
                    .ValueGeneratedOnAdd()
                    .HasColumnType("BIGINT");

                property = Property<IdentityRow>(model, nameof(IdentityRow.Id));

                break;
            default:
                model
                    .Entity<IdentityRow>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                property = Property<IdentityRow>(model, nameof(IdentityRow.Id));

                break;
        }

        // Act
        var identity = policy.IsServerIdentity(property);

        // Assert
        Assert.False(identity);
    }

    /// <summary>A generated property of a complex type has no entity key and is not a server identity.</summary>
    [Fact]
    public void IsServerIdentity_ComplexTypeProperty_IsNotAServerIdentity()
    {
        // Arrange
        var (policy, model) = Create();
        model
            .Entity<OwnerRow>()
            .ComplexProperty(row => row.Part)
            .Property(part => part.Value)
            .ValueGeneratedOnAdd();

        var complex = (IConventionProperty)model.Model
            .FindEntityType(typeof(OwnerRow))!
            .FindComplexProperty(nameof(OwnerRow.Part))!
            .ComplexType
            .FindProperty(nameof(OwnedPart.Value))!;

        // Act
        var identity = policy.IsServerIdentity(complex);

        // Assert
        Assert.False(identity);
    }

    private static (SqliteGraphModelPolicy Policy, ModelBuilder Model) Create()
    {
        using var context = new DbContext(
            new DbContextOptionsBuilder().UseSqlite("Data Source=:memory:")
                .Options);

        var policy = new SqliteGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        return (policy, new ModelBuilder(SqliteConventionSetBuilder.Build()));
    }

    private static IConventionProperty Property<TEntity>(
        ModelBuilder model,
        string name
    ) => (IConventionProperty)model.Model
        .FindEntityType(typeof(TEntity))!
        .FindProperty(name)!;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IdentityRow
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CompositeRow
    {
        public long Id { get; set; }
        public long Part { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GuidRow
    {
        public Guid Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OwnerRow
    {
        public long Id { get; set; }
        public OwnedPart Part { get; set; } = new();
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OwnedPart
    {
        public long Value { get; set; }
    }
}
