namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData("enum('a','longer')", 6)]
    [InlineData("set('a','bc')", 4)]
    [InlineData("enum('O''Brien','x')", 7)]
    [InlineData("enum('a,b','x')", 3)]
    [InlineData("enum('',' ')", 0)]
    [InlineData("enum(\"a\",\"bc\")", 2)]
    [InlineData("enum('a' 'b','c')", 2)]
    [InlineData("enum('x\\\\y')", 4)]
    [InlineData("enum('a\\'b')", 3)]
    [InlineData("enum('x\\%')", 3)]
    [InlineData("enum('\U0001F600','a')", 1)]
    public void TryRead_FiniteTextCapacity_PreservesAllLegalLiteralInterpretations(
        string type,
        int expected
    )
    {
        // Arrange
        var source = type.AsSpan();

        // Act
        var parsed = MySqlGraphFiniteTextFacetReader.TryRead(
            source,
            out var facet);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expected, facet.MaximumCharacters);
        Assert.Null(facet.DeclaredCharacterSet);
        Assert.Null(facet.DeclaredCollation);
    }

    [Theory]
    [InlineData("enum()")]
    [InlineData("enum('a',)")]
    [InlineData("enum('a)")]
    [InlineData("enum('a'); SELECT 1")]
    [InlineData("enum(CONCAT('a','b'))")]
    [InlineData("enum(_latin1'a')")]
    [InlineData("enum('a'/*ignored*/)")]
    [InlineData("set('a,b')")]
    [InlineData("enum('a') COLLATE utf8mb4_unicode_ci COLLATE utf8mb4_bin")]
    public void TryRead_FiniteTextReader_RejectsUnqualifiedWholeDeclarations(
        string type
    )
    {
        // Arrange
        var source = type.AsSpan();

        // Act
        var parsed = MySqlGraphFiniteTextFacetReader.TryRead(source, out _);

        // Assert
        Assert.False(parsed);
    }

    [Theory]
    [InlineData("ENUM ( 'a' , 'bb' ) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci", 2)]
    [InlineData("set('a','b') CHARSET='utf8mb4' COLLATE `utf8mb4_unicode_ci`", 3)]
    public void TryRead_FiniteTextReader_RetainsExplicitDomainTokens(
        string type,
        int expected
    )
    {
        // Arrange
        var source = type.AsSpan();

        // Act
        var parsed = MySqlGraphFiniteTextFacetReader.TryRead(
            source,
            out var facet);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expected, facet.MaximumCharacters);
        Assert.Equal("utf8mb4", facet.DeclaredCharacterSet);
        Assert.Equal("utf8mb4_unicode_ci", facet.DeclaredCollation);
    }
}
