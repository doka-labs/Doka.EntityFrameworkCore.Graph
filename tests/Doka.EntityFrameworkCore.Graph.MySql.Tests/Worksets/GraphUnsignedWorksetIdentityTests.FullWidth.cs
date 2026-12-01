namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphUnsignedWorksetIdentityTests
{
    [Theory]
    [InlineData(nameof(WidthRow.UnsignedByte), "tinyint unsigned", 1L)]
    [InlineData(nameof(WidthRow.UnsignedShort), "smallint unsigned", 2L)]
    [InlineData(nameof(WidthRow.UnsignedInt), "int unsigned", 4L)]
    [InlineData(nameof(WidthRow.UnsignedLong), "bigint unsigned", 8L)]
    [InlineData(nameof(WidthRow.SignedByte), "tinyint", 1L)]
    [InlineData(nameof(WidthRow.SignedShort), "smallint", 2L)]
    [InlineData(nameof(WidthRow.SignedInt), "int", 4L)]
    [InlineData(nameof(WidthRow.SignedLong), "bigint", 8L)]
    public void FullWidth_CompleteNativeIntegerWidth_UsesTheActualPinnedSignedOrUnsignedPropertyMapping(
        string propertyName,
        string nativeType,
        long expectedWidth
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=UnsignedWidths;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new OfflineConnectionGuard())
            .Options;

        using var context = new NativeContext(options)
        {
            Configuration = model => model
                .Entity<WidthRow>()
                .ToTable("UnsignedWidths")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id),
            EngineVersion = new Version(12, 3, 3),
        };

        var property = context.Model.FindEntityType(typeof(WidthRow))!.FindProperty(propertyName)!;
        var mapping = property.GetRelationalTypeMapping();

        // Act
        var width = MySqlGraphIdentityFacts.FullWidth(
            [property],
            context.GetService<IRelationalTypeMappingSource>());

        // Assert
        Assert.Equal(nativeType, mapping.StoreTypeNameBase);
        Assert.Equal(expectedWidth, width);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
