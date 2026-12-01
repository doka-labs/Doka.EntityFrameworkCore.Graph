namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Preserves compound ordering, explicit null placement and converter-selected provider values.</summary>
    [Theory]
    [InlineData(false, GraphNodeIndexNullOrder.First)]
    [InlineData(false, GraphNodeIndexNullOrder.Last)]
    [InlineData(true, GraphNodeIndexNullOrder.First)]
    [InlineData(true, GraphNodeIndexNullOrder.Last)]
    public async Task ToArrayAsync_CompoundConvertedOrder_MatchesSqlite(
        bool descending,
        GraphNodeIndexNullOrder nullOrder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        OrderRow[] rows =
        [
            new()
            {
                Id = 1,
                Group = 1,
                Rank = null,
                Code = new SortCode(1),
            },
            new()
            {
                Id = 2,
                Group = 1,
                Rank = 1,
                Code = new SortCode(1),
            },
            new()
            {
                Id = 3,
                Group = 1,
                Rank = 1,
                Code = new SortCode(9),
            },
            new()
            {
                Id = 4,
                Group = 0,
                Rank = 2,
                Code = new SortCode(2),
            },
            new()
            {
                Id = 5,
                Group = 0,
                Rank = null,
                Code = new SortCode(7),
            },
        ];

        // WHY: The callee only reads this params array; nothing is stored into it.
        // ReSharper disable once CoVariantArrayConversion
        context.AddRange(rows);
        await context.SaveChangesAsync(cancellationToken);
        var descriptor = Key<CompoundKey>(
            context,
            [nameof(OrderRow.Group), nameof(OrderRow.Rank), nameof(OrderRow.Code)],
            [[nameof(CompoundKey.Group)], [nameof(CompoundKey.Rank)], [nameof(CompoundKey.Code)]]);

        var comparer = GraphNodeIndexKeyOrder.Create<CompoundKey>(descriptor, descending, nullOrder, Sqlite);
        var nullFirst = nullOrder is GraphNodeIndexNullOrder.First;
        var query = descending
            ? context
                .Rows
                .OrderByDescending(row => row.Group)
                .ThenBy(row => row.Rank == null != nullFirst)
                .ThenByDescending(row => row.Rank)
                .ThenByDescending(row => row.Code)
            : context
                .Rows
                .OrderBy(row => row.Group)
                .ThenBy(row => row.Rank == null != nullFirst)
                .ThenBy(row => row.Rank)
                .ThenBy(row => row.Code);

        // Act
        var expected = await query
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        Array.Sort(
            rows,
            (left, right) => comparer.Compare(
                new CompoundKey(left.Group, left.Rank, left.Code),
                new CompoundKey(right.Group, right.Rank, right.Code)));

        // Assert
        Assert.Equal(expected, rows.Select(row => row.Id));
        Assert.Equal(
            GraphSupportStatus.Supported,
            GraphNodeIndexKeyOrder.Inspect(descriptor, nullOrder, Sqlite)
                .Status);
    }

    /// <summary>Qualifies SQLite's three encoded BINARY orders and its UTF-8 built-in text collations.</summary>
    [Theory]
    [InlineData("BINARY", "UTF-8")]
    [InlineData("BINARY", "UTF-16le")]
    [InlineData("BINARY", "UTF-16be")]
    [InlineData("NOCASE", "UTF-8")]
    [InlineData("RTRIM", "UTF-8")]
    public async Task ToArrayAsync_TextOrder_MatchesActualDatabaseEncoding(
        string collation,
        string encoding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA encoding = '{encoding}'";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        string[] values = ["a", "A", "a ", "a  ", "b", "\u0100", "\u00ff", "\U00010000", "\ue000", "\0a", "\0b"];

        // WHY: Preserve input ordinals so native-equal collation aliases can be compared with a unique tie-breaker.
        for (var index = 0; index < values.Length; index++)
        {
            context.Add(
                new OrderRow
                {
                    Id = index + 1,
                    Text = values[index],
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        var descriptor = Key<string>(context, [nameof(OrderRow.Text)], [[]], collation);
        var comparer = GraphNodeIndexKeyOrder.Create<string>(
            descriptor,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            Sqlite,
            encoding);

        // Act
        var native = await context
            .Rows
            .OrderBy(row => EF.Functions.Collate(row.Text, collation))
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var managed = Enumerable
            .Range(0, values.Length)
            .ToArray();

        Array.Sort(
            managed,
            (left, right) =>
            {
                var comparison = comparer.Compare(values[left], values[right]);

                return comparison is 0
                    ? left.CompareTo(right)
                    : comparison;
            });

        // Assert
        Assert.Equal(native, managed.Select(index => (long)index + 1));
    }
}
