namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphLiteralKeyComponentTests
{
    [Theory]
    [InlineData("closure")]
    [InlineData("getter")]
    [InlineData("method")]
    [InlineData("null")]
    [InlineData("conversion")]
    public void Create_SourceLiteralGrammar_RejectsExecutableOrNullableIdentityParts(
        string variant
    )
    {
        // Arrange
        var shape = GraphKey.Components(
            (LiteralKey key) => new
            {
                key.Kind,
                key.Id,
            },
            parts => new LiteralKey(parts.Kind, parts.Id));

        // WHY: This negative case requires a closure member; a constant would test a different accepted shape.
        // ReSharper disable once ConvertToConstant.Local
        var captured = (byte)0;
        var getter = new LiteralGetter();

        // Act
        var error = Record.Exception(() =>
        {
            switch (variant)
            {
                case "closure":
                    _ = GraphComponentSelection.Create<LiteralUser, LiteralKey, LiteralParts>(
                        PartsShape(),
                        row => new LiteralParts(captured, row.Id));

                    break;
                case "getter":
                    _ = GraphComponentSelection.Create(
                        PartsShape(),
                        (LiteralUser row) => new LiteralParts(getter.Kind, row.Id));

                    break;
                case "method":
                    _ = GraphComponentSelection.Create(
                        PartsShape(),
                        (LiteralUser row) => new LiteralParts(getter.Read(), row.Id));

                    break;
                case "null":
                    _ = GraphKeyExpressionShape.ProjectionMapped(
                        Expression.Constant(null, typeof(string)),
                        Expression.Parameter(typeof(LiteralUser), "row"));

                    break;
                case "conversion":
                    var parameter = Expression.Parameter(typeof(LiteralUser), "row");
                    _ = GraphKeyExpressionShape.ProjectionMapped(
                        Expression.Convert(Expression.Constant(0), typeof(byte)),
                        parameter);

                    break;
            }
        });

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(0, getter.Calls);
        Assert.NotNull(shape);
    }
}
