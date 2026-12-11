namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphTypeTokenTests
{
    public static TheoryData<Type> LoadableTypes =>
    [
        typeof(long),
        typeof(string),
        typeof(GraphTypeTokenTests),
        typeof(NestedGraph),
        typeof(GraphAccess<long, long, long>),
        typeof(SimpleEdgeKey<Guid>),
        typeof((int, long?)),
        typeof(NestedGraph[]),
        typeof(long[,]),
    ];

    [Theory]
    [MemberData(nameof(LoadableTypes))]
    public void LoadType_TokenOfAType_LoadsThatType(
        Type type
    )
    {
        // Arrange
        var token = GraphCompiledModelBindings.TypeToken(type);

        // Act
        var loaded = GraphCompiledModelBindings.LoadType(token);

        // Assert
        Assert.Equal(type, loaded);
    }

    [Theory]
    [InlineData("")]
    [InlineData(":")]
    [InlineData(":System.Int64")]
    [InlineData("System.Private.CoreLib")]
    [InlineData("System.Private.CoreLib:")]
    [InlineData("System.Private.CoreLib:System.Missing")]
    [InlineData("System.Private.CoreLib:system.int64")]
    [InlineData("Doka.Missing:Doka.Missing.Graph")]
    [InlineData("Doka.EntityFrameworkCore.Graph:System.Int64")]
    [InlineData("A1|not-base64")]
    [InlineData("Ax|U3lzdGVtLlByaXZhdGUuQ29yZUxpYjpTeXN0ZW0uSW50NjQ=")]
    [InlineData("G|not-base64|not-base64")]
    [InlineData("G|U3lzdGVtLlByaXZhdGUuQ29yZUxpYjpTeXN0ZW0uSW50NjQ=|U3lzdGVtLlByaXZhdGUuQ29yZUxpYjpTeXN0ZW0uSW50NjQ=")]
    public void LoadType_UnresolvableOrNoncanonicalToken_ReturnsNull(
        string token
    )
    {
        // Act
        var loaded = GraphCompiledModelBindings.LoadType(token);

        // Assert
        Assert.Null(loaded);
    }

    [Fact]
    public void LoadType_GenericArgumentThatCannotLoad_ReturnsNull()
    {
        // Arrange
        var token = GraphCompiledModelBindings
            .TypeToken(typeof(List<long>))
            .Replace(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(GraphCompiledModelBindings.TypeToken(typeof(long)))),
                Convert.ToBase64String("Doka.Missing:Doka.Missing.Key"u8),
                StringComparison.Ordinal);

        // Act
        var loaded = GraphCompiledModelBindings.LoadType(token);

        // Assert
        Assert.Null(loaded);
    }

    public sealed class NestedGraph : GraphAccess<long, long, long>;
}
