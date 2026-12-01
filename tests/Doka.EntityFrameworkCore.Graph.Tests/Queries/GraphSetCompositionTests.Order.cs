namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public void Order_UnwrappedNullableOrderKey_RetainsTheDeclaredProviderValueCodecWithoutIo()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<NullableOrderRow>()
                .HasKey(row => row.Id);

            model
                .Entity<NullableOrderRow>()
                .Property(row => row.Code)
                .HasConversion(new ValueConverter<OrderCode, string>(code => code.Value, value => new OrderCode(value)))
                .HasColumnType("varchar(64)")
                .UseCollation("utf8mb4_unicode_ci");
        });

        var row = Expression.Parameter(typeof(NullableOrderRow), "row");
        var native = Expression.Property(row, nameof(NullableOrderRow.Code));
        var graph = Expression.Constant(new GraphReference<int>(7));
        var reference = typeof(NodeReference<int, OrderCode>)
            .GetConstructors()[0];

        var selector = Expression.Lambda<Func<NullableOrderRow, NodeReference<int, OrderCode>>>(
            Expression.New(reference, graph, Expression.Convert(native, typeof(OrderCode))),
            row);

        var field = Expression.Lambda<Func<NullableOrderRow, OrderCode?>>(native, row);
        var codec = context.Model.FindEntityType(typeof(NullableOrderRow))!.FindProperty(nameof(NullableOrderRow.Code))!
            .GetRelationalTypeMapping()
            .Converter;

        var relation = GraphQueryRelation.Create(
            context.Set<NullableOrderRow>(),
            selector,
            [new GraphQueryOrder(field, false, PositionConverter: codec)]);

        // Act
        var ordered = relation.Order(
            (Expression<Func<NodeReference<int, OrderCode>, OrderCode>>)(node => node.Key),
            true,
            false);

        // Assert
        var converter = Assert.IsType<ValueConverter>(ordered.RawOrder[0].PositionConverter, exactMatch: false);
        Assert.Equal(typeof(OrderCode), converter.ModelClrType);
        Assert.Equal(typeof(string), converter.ProviderClrType);
        Assert.Equal(typeof(OrderCode), ordered.RawOrder[0].Key.ReturnType);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
