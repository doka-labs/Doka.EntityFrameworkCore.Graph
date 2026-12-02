namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies supplied identity values and native text literals with each provider's own insert rules.</summary>
public sealed class GraphProviderInsertFactsTests
{
    /// <summary>
    /// Only a SQL Server IDENTITY and a PostgreSQL GENERATED ALWAYS identity refuse a supplied value; sequence,
    /// BY DEFAULT, serial, rowid and AUTO_INCREMENT keys take it.
    /// </summary>
    [Theory]
    [InlineData("sqlserver-identity", true, true)]
    [InlineData("sqlserver-sequence", false, false)]
    [InlineData("postgres-always", true, true)]
    [InlineData("postgres-by-default", true, false)]
    [InlineData("postgres-serial", true, false)]
    [InlineData("sqlite-rowid", true, false)]
    [InlineData("mysql-auto-increment", true, false)]
    public void RejectsSuppliedIdentity_GeneratedKey_FollowsTheInsertRuleOfTheProvider(
        string mapping,
        bool identity,
        bool rejects
    )
    {
        // Arrange
        using var context = CreateContext(mapping);
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var property = (IConventionProperty)context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(InsertRow))!
            .FindProperty(nameof(InsertRow.Id))!;

        // Act
        var actualIdentity = policy.IsServerIdentity(property);
        var actualRejects = policy.RejectsSuppliedIdentity(property);

        // Assert
        Assert.Equal(identity, actualIdentity);
        Assert.Equal(rejects, actualRejects);
    }

    /// <summary>
    /// SQL Server reads text outside ASCII in an N literal, whether the column is varchar or nvarchar; ASCII text, the
    /// other providers and numbers keep the literal that EF Core renders.
    /// </summary>
    [Theory]
    [InlineData("sqlserver-varchar", "Ж", "N'Ж'")]
    [InlineData("sqlserver-varchar", "it's", "'it''s'")]
    [InlineData("sqlserver-nvarchar", "Ж", "N'Ж'")]
    [InlineData("postgres-varchar", "Ж", "'Ж'")]
    [InlineData("sqlite-text", "Ж", "'Ж'")]
    [InlineData("mysql-varchar", "Ж", "'Ж'")]
    public void SqlLiteral_Text_IsReadAsTheDeclaredValue(
        string mapping,
        string value,
        string expected
    )
    {
        // Arrange
        using var context = CreateContext(mapping);
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var typeMapping = context
            .Model
            .FindEntityType(typeof(InsertRow))!
            .FindProperty(nameof(InsertRow.Text))!
            .GetRelationalTypeMapping();

        // Act
        var literal = policy.SqlLiteral(typeMapping, value);

        // Assert
        Assert.Equal(expected, literal);
    }

    /// <summary>A number keeps the literal that EF Core renders on SQL Server.</summary>
    [Fact]
    public void SqlLiteral_Number_KeepsTheLiteralOfEfCore()
    {
        // Arrange
        using var context = CreateContext("sqlserver-identity");
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var typeMapping = context
            .Model
            .FindEntityType(typeof(InsertRow))!
            .FindProperty(nameof(InsertRow.Id))!
            .GetRelationalTypeMapping();

        // Act
        var literal = policy.SqlLiteral(typeMapping, 1046L);

        // Assert
        Assert.Equal("CAST(1046 AS bigint)", literal);
    }

    private static MappingContext CreateContext(
        string mapping
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();

        switch (mapping
            .Split('-')[0])
        {
            case "sqlserver":
                builder.UseSqlServer(
                    "Server=127.0.0.1;Database=GraphAcceptance;User Id=offline;Password=offline;Encrypt=false",
                    provider => provider.UseGraphs());

                break;
            case "postgres":
                builder.UseNpgsql("Host=127.0.0.1;Database=GraphAcceptance", provider => provider.UseGraphs());

                break;
            case "sqlite":
                builder.UseSqlite("Data Source=:memory:", provider => provider.UseGraphs());

                break;
            default:
                builder.UseMySql(
                    "Server=127.0.0.1;Database=GraphAcceptance;UserID=offline;",
                    MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                    provider => provider.UseGraphs());

                break;
        }

        builder.ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>();

        return new MappingContext(builder.Options)
        {
            Configuration = model => Configure(model, mapping),
        };
    }

    private static void Configure(
        ModelBuilder model,
        string mapping
    )
    {
        var row = model.Entity<InsertRow>();
        row
            .ToTable("InsertRows")
            .HasKey(item => item.Id);

        var key = row.Property(item => item.Id);
        var text = row
            .Property(item => item.Text)
            .HasMaxLength(64);

        switch (mapping)
        {
            case "sqlserver-sequence":
                SqlServerPropertyBuilderExtensions.UseSequence(key);

                break;
            case "postgres-always":
                key.UseIdentityAlwaysColumn();

                break;
            case "postgres-by-default":
                key.UseIdentityByDefaultColumn();

                break;
            case "postgres-serial":
                key.UseSerialColumn();

                break;
            case "sqlserver-varchar":
                text
                    .HasColumnType("varchar(64)")
                    .IsUnicode()
                    .UseCollation("Cyrillic_General_100_BIN2");

                break;
            case "sqlserver-nvarchar":
                text.IsUnicode();

                break;
            case "postgres-varchar":
            case "mysql-varchar":
                text.HasColumnType("varchar(64)");

                break;
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InsertRow
    {
        public long Id { get; set; }
        public string Text { get; set; } = string.Empty;
    }
}
