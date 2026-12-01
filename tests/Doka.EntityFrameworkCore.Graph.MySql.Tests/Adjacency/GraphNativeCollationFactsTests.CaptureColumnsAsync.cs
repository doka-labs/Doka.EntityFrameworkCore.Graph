namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeCollationFactsTests
{
    /// <summary>Requires default binary Guid witnesses and Unicode columns to coexist with real FKs.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task CaptureColumnsAsync_DefaultBinaryGuidWitnesses_PreserveNativeFkAndCharacterFacets(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        List<NativeColumn> columns = [];

        // Act
        var failure = await Record.ExceptionAsync(() => CaptureColumnsAsync(
            target,
            layout,
            named,
            columns,
            cancellationToken));

        // Assert
        Assert.Null(failure);
        Assert.NotEmpty(columns);
        Assert.Contains(columns, column => column.Type == "binary");
        Assert.Contains(columns, column => column.Type == "bigint");
        Assert.Contains(columns, column => column.Type == "varchar");
        Assert.All(
            columns.Where(column => column.Type is "binary"
                or "varbinary"
                or "bigint"
                or "int"
                or "tinyint"
                or "blob"
                or "longblob"),
            column =>
            {
                Assert.Null(column.Charset);
                Assert.Null(column.Collation);
            });

        Assert.All(
            columns.Where(column => column.Type == "varchar"),
            column =>
            {
                Assert.Equal("utf8mb4", column.Charset);
                Assert.Equal("utf8mb4_unicode_ci", column.Collation);
            });
    }

    /// <summary>Preserves actual character Guid storage and independently declared finite collations.</summary>
    [Theory]
    [MemberData(nameof(CharacterControls))]
    public async Task CaptureColumnsAsync_CharacterGuidAndDeclaredFiniteDomains_PreserveTheirNativeComparison(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var finiteType = mode switch
        {
            "enum" => "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
            "set" => "set('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
            _ => null,
        };

        List<NativeColumn> columns = [];

        // Act
        var failure = await Record.ExceptionAsync(() => CaptureColumnsAsync(
            target,
            "both",
            false,
            columns,
            cancellationToken,
            characterGuid: true,
            finiteType: finiteType));

        // Assert
        Assert.Null(failure);
        Assert.Contains(columns, column => column.Type == "char");
        Assert.All(
            columns.Where(column => column.Type == "char"),
            column =>
            {
                Assert.Equal("utf8mb4", column.Charset);
                Assert.Equal("utf8mb4_unicode_ci", column.Collation);
            });

        if (finiteType is not null)
        {
            Assert.Contains(columns, column => column.Type == mode);
            Assert.All(
                columns.Where(column => column.Type == mode),
                column =>
                {
                    Assert.Equal("utf8mb4", column.Charset);
                    Assert.Equal("utf8mb4_bin", column.Collation);
                });
        }
        else
        {
            Assert.Contains(columns, column => column.Type == "varchar");
            Assert.All(
                columns.Where(column => column.Type == "varchar"),
                column =>
                {
                    Assert.Equal("utf8mb4", column.Charset);
                    Assert.Equal("utf8mb4_unicode_ci", column.Collation);
                });
        }
    }
}
