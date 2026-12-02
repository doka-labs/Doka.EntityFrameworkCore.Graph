namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Bounds the native key width that decides whether an InnoDB index can order a complete key.</summary>
public sealed class GraphNativeKeyWidthTests
{
    // WHY: The documented storage of each native type is the lower bound the key width must reach; the values are the
    // maxima from https://dev.mysql.com/doc/refman/8.4/en/storage-requirements.html (DATE 3, TIME 3 + 3 fractional,
    // DATETIME 5 + 3, TIMESTAMP 4 + 3, YEAR 1, FLOAT 4, DOUBLE 8, BIT(M) (M+7)/8, ENUM up to 2, SET up to 8,
    // DECIMAL 4 bytes per nine digits plus leftover digits, CHAR(M) M x 4 for utf8mb4) and the 128-bit MariaDB UUID
    // from https://mariadb.com/kb/en/uuid-data-type/.
    [Theory]
    [InlineData(nameof(KeyWidthRow.Date), "date", 3L)]
    [InlineData(nameof(KeyWidthRow.Time), "time(6)", 6L)]
    [InlineData(nameof(KeyWidthRow.DateTime), "datetime(6)", 8L)]
    [InlineData(nameof(KeyWidthRow.Timestamp), "timestamp(6)", 7L)]
    [InlineData(nameof(KeyWidthRow.Year), "year", 1L)]
    [InlineData(nameof(KeyWidthRow.Ratio), "float", 4L)]
    [InlineData(nameof(KeyWidthRow.Measure), "double", 8L)]
    [InlineData(nameof(KeyWidthRow.Bits), "bit(10)", 2L)]
    [InlineData(nameof(KeyWidthRow.Choice), "enum('a','b')", 2L)]
    [InlineData(nameof(KeyWidthRow.Flags), "set('a','b')", 8L)]
    [InlineData(nameof(KeyWidthRow.Amount), "decimal(65,30)", 30L)]
    [InlineData(nameof(KeyWidthRow.Identifier), "uuid", 16L)]
    [InlineData(nameof(KeyWidthRow.Code), "char(10)", 40L)]
    public void FullWidth_NativeType_IsAtLeastItsDocumentedStorage(
        string propertyName,
        string columnType,
        long documented
    )
    {
        // Arrange
        using var context = CreateContext(columnType, propertyName);
        var property = context.Model.FindEntityType(typeof(KeyWidthRow))!.FindProperty(propertyName)!;

        // Act
        var width = MySqlGraphIdentityFacts.FullWidth(
            [property],
            context.GetService<IRelationalTypeMappingSource>());

        // Assert
        Assert.NotNull(width);
        Assert.True(width >= documented, $"{columnType}: {width} < {documented}");
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>
    /// Character columns without known bytes per character for the actual character set have no finite width, so the
    /// key is not proven to fit an ordered index.
    /// </summary>
    [Fact]
    public void FullWidth_CharacterColumnWithoutKnownCharacterWidth_IsUnknown()
    {
        // Arrange
        using var context = CreateContext("char(10)", nameof(KeyWidthRow.Code));
        var property = context.Model.FindEntityType(typeof(KeyWidthRow))!.FindProperty(nameof(KeyWidthRow.Code))!;

        // Act
        var width = MySqlGraphIdentityFacts.FullWidth(
            [property],
            context.GetService<IRelationalTypeMappingSource>(),
            new Dictionary<IReadOnlyProperty, int>());

        // Assert
        Assert.Null(width);
    }

    private static NativeContext CreateContext(
        string columnType,
        string propertyName
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=KeyWidths;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new OfflineConnectionGuard())
            .Options;

        return new NativeContext(options)
        {
            Configuration = model =>
            {
                var entity = model
                    .Entity<KeyWidthRow>()
                    .ToTable("KeyWidths")
                    .UseStorageEngine("InnoDB");

                entity.HasKey(row => row.Id);
                entity
                    .Property(propertyName)
                    .HasColumnType(columnType);
            },
            EngineVersion = new Version(12, 3, 3),
        };
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KeyWidthRow
    {
        public long Id { get; set; }
        public DateOnly Date { get; set; }
        public TimeOnly Time { get; set; }
        public DateTime DateTime { get; set; }
        public DateTime Timestamp { get; set; }
        public short Year { get; set; }
        public float Ratio { get; set; }
        public double Measure { get; set; }
        public ulong Bits { get; set; }
        public string Choice { get; set; } = string.Empty;
        public string Flags { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public Guid Identifier { get; set; }
        public string Code { get; set; } = string.Empty;
    }
}
