namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies shared escape decoding while retaining distinct catalog and declaration grammars.</summary>
public sealed class GraphSharedNativeGrammarTests
{
    /// <summary>Both native string consumers preserve control escapes and non-LIKE wildcard backslashes.</summary>
    [Fact]
    public void TryReadCatalogLiteral_ScalarAndFiniteDeclarationDecoding_PreserveTheSameNativeEscapes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        const string literal = "'line\\nnext\\_part'";
        const string declaration = "enum('line\\nnext\\_part')";

        // Act
        var scalarAccepted = MySqlGraphSqlStringLexical.TryReadCatalogLiteral(
            literal,
            execution,
            cancellationToken,
            out var scalar);

        var finiteAccepted = MySqlGraphFiniteTextFacetReader.EquivalentMembers(
            declaration,
            false,
            ["line\nnext\\_part"]);

        // Assert
        Assert.True(scalarAccepted);
        Assert.Equal("line\nnext\\_part", scalar);
        Assert.True(finiteAccepted);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
