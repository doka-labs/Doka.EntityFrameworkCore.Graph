using System.Data.SqlTypes;

namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Keeps node tie order explicit and independent from a native case-insensitive text collation.</summary>
    [Fact]
    public void Create_CanonicalIdentityOrder_DoesNotClaimNativeTextOrder()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var key = Key<string>(context, [nameof(OrderRow.Text)], [[]], "NOCASE");
        var custom = Key<SortCode>(context, [nameof(OrderRow.Code)], [[]]);

        // Act
        var native = GraphNodeIndexKeyOrder.Create<string>(key, false, GraphNodeIndexNullOrder.Unspecified, Sqlite);
        var identity = GraphNodeIndexKeyOrder.CreateIdentity<string>(key);
        var convertedIdentity = GraphNodeIndexKeyOrder.CreateIdentity<SortCode>(custom);

        // Assert
        Assert.Equal(0, native.Compare("a", "A"));
        Assert.Equal(Math.Sign(string.CompareOrdinal("a", "A")), identity.Compare("a", "A"));
        Assert.Equal(1, convertedIdentity.Compare(new SortCode(1), new SortCode(9)));
    }

    /// <summary>Uses SQL Server's framework scalar oracles rather than CLR Guid or ordinary BLOB order.</summary>
    [Fact]
    public void Create_SqlServerRecipes_MatchSqlTypes()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var guidKey = Key<Guid>(context, [nameof(OrderRow.SqlGuid)], [[]]);
        var binaryKey = Key<byte[]>(context, [nameof(OrderRow.SqlBinary)], [[]]);
        const string? provider = "Microsoft.EntityFrameworkCore.SqlServer";
        Guid[] guids =
        [
            Guid.Parse("10000000-0000-0000-0000-000000000000"),
            Guid.Parse("00000000-0000-0000-0000-000000000001"),
        ];

        byte[] firstBinary = [1];
        byte[] secondBinary = [1, 0, 0];

        // Act
        var guidOrder = GraphNodeIndexKeyOrder.Create<Guid>(
            guidKey,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            provider);

        var binaryOrder = GraphNodeIndexKeyOrder.Create<byte[]>(
            binaryKey,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            provider);

        var guidComparison = guidOrder.Compare(guids[0], guids[1]);
        var binaryComparison = binaryOrder.Compare(firstBinary, secondBinary);

        // Assert
        Assert.Equal(
            Math.Sign(
                new SqlGuid(guids[0])
                    .CompareTo(new SqlGuid(guids[1]))),
            Math.Sign(guidComparison));

        Assert.NotEqual(
            Math.Sign(
                guids[0]
                    .CompareTo(guids[1])),
            Math.Sign(guidComparison));

        Assert.Equal(
            new SqlBinary(firstBinary)
                .CompareTo(new SqlBinary(secondBinary)),
            binaryComparison);

        Assert.Equal(0, binaryComparison);
    }

    /// <summary>Places PostgreSQL floating NaN above infinity in both comparison directions.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_PostgreSqlNaN_UsesNativeHighOrder(
        bool descending
    )
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var key = Key<double>(context, [nameof(OrderRow.FloatingValue)], [[]]);

        // Act
        var comparer = GraphNodeIndexKeyOrder.Create<double>(
            key,
            descending,
            GraphNodeIndexNullOrder.Unspecified,
            "Npgsql.EntityFrameworkCore.PostgreSQL");

        var comparison = comparer.Compare(double.NaN, double.PositiveInfinity);

        // Assert
        Assert.Equal(
            descending
                ? -1
                : 1,
            comparison);

        Assert.Equal(0, comparer.Compare(double.NaN, double.NaN));
        Assert.Equal(0, comparer.Compare(-0d, 0d));
    }
}
