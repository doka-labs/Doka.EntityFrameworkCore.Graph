namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Checks the supported primitive, binary, clock and GUID orders against actual SQLite ordering.</summary>
    [Fact]
    public async Task ScalarParity_NativeScalarRecipes_MatchSqlite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(
            new OrderRow
            {
                Id = 1,
                Group = -7,
                Flag = true,
                Category = OrderCategory.Later,
                Blob = [1, 0],
                Instant = new DateTime(2024, 2, 1),
                Day = new DateOnly(2024, 2, 1),
                Clock = new TimeOnly(12, 1),
                CanonicalGuid = Guid.Parse("10000000-0000-0000-0000-000000000000"),
            },
            new OrderRow
            {
                Id = 2,
                Group = 2,
                Flag = false,
                Category = OrderCategory.Earlier,
                Blob = [1],
                Instant = new DateTime(2023, 12, 31),
                Day = new DateOnly(2023, 12, 31),
                Clock = new TimeOnly(2, 1),
                CanonicalGuid = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            });

        await context.SaveChangesAsync(cancellationToken);

        // Act
        bool[] results =
        [
            await ScalarParity(context, nameof(OrderRow.Group), row => row.Group, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Flag), row => row.Flag, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Category), row => row.Category, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Blob), row => row.Blob, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Instant), row => row.Instant, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Day), row => row.Day, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Clock), row => row.Clock, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.CanonicalGuid), row => row.CanonicalGuid, cancellationToken),
        ];

        // Assert
        Assert.All(results, Assert.True);
    }
}
