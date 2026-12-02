namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameExpression_ComparisonProof_EquatesOnlyTheImplicitAndExplicitReferenceReceiverUpcast(
        bool equality
    )
    {
        // Arrange
        var first = Expression.Parameter(typeof(string), "first");
        var second = Expression.Parameter(typeof(string), "second");
        var method = typeof(object).GetMethod(
            equality
                ? nameof(object.Equals)
                : nameof(GetHashCode),
            equality
                ? [typeof(object)]
                : Type.EmptyTypes)!;

        Expression[] arguments = equality
            ? [second]
            : [];

        ParameterExpression[] parameters = equality
            ? [first, second]
            : [first];

        var implicitReceiver = Expression.Lambda(Expression.Call(first, method, arguments), parameters);
        var explicitReceiver = Expression.Lambda(
            Expression.Call(
                Expression.Convert(first, typeof(object)),
                method,
                arguments),
            parameters);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(implicitReceiver, explicitReceiver);

        // Assert
        Assert.True(same);
        Assert.False(
            ExpressionEqualityComparer.Instance.Equals(
                implicitReceiver,
                explicitReceiver));
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesDifferentVirtualMethodDeclarations()
    {
        // Arrange
        var value = Expression.Parameter(typeof(string), "value");
        var baseMethod = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var overrideMethod = typeof(string).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var first = Expression.Lambda(Expression.Call(value, baseMethod), value);
        var second = Expression.Lambda(Expression.Call(value, overrideMethod), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.NotEqual(baseMethod, overrideMethod);
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesBoxing()
    {
        // Arrange
        var value = Expression.Parameter(typeof(int), "value");
        var method = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var first = Expression.Lambda(Expression.Call(value, method), value);
        var second = Expression.Lambda(Expression.Call(Expression.Convert(value, typeof(object)), method), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesDowncasts()
    {
        // Arrange
        var value = Expression.Parameter(typeof(object), "value");
        var method = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var first = Expression.Lambda(Expression.Call(value, method), value);
        var second = Expression.Lambda(Expression.Call(Expression.Convert(value, typeof(string)), method), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesAUserDefinedConversion()
    {
        // Arrange
        var value = Expression.Parameter(typeof(ReferenceConversionSource), "value");
        var method = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var conversion = Expression.Convert(value, typeof(ReferenceConversionTarget));
        var first = Expression.Lambda(Expression.Call(value, method), value);
        var second = Expression.Lambda(Expression.Call(conversion, method), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.NotNull(conversion.Method);
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesMethodArgumentsWithoutReferenceConversionRewriting()
    {
        // Arrange
        var left = Expression.Parameter(typeof(string), "left");
        var right = Expression.Parameter(typeof(string), "right");
        var method = typeof(object).GetMethod(nameof(object.Equals), [typeof(object)])!;
        var first = Expression.Lambda(Expression.Call(left, method, right), left, right);
        var second = Expression.Lambda(
            Expression.Call(left, method, Expression.Convert(right, typeof(object))),
            left,
            right);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.False(same);
    }
}
