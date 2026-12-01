namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

// WHY: The expectations follow the documented native rules: trailing spaces are deleted from ENUM and SET members,
// a SET has at most 64 members, adjacent quoted strings are concatenated, a quote is written doubled or escaped, and
// backslash sequences apply unless NO_BACKSLASH_ESCAPES is enabled.
// https://dev.mysql.com/doc/refman/8.4/en/enum.html
// https://dev.mysql.com/doc/refman/8.4/en/set.html
// https://dev.mysql.com/doc/refman/8.4/en/string-literals.html
/// <summary>Reads declared ENUM/SET store types with MySQL's literal, trailing-space and attribute rules.</summary>
public sealed class GraphFiniteTextFacetTests
{
    /// <summary>
    /// A finite declaration yields its widest possible stored value: the longest ENUM member, or all SET members joined
    /// by commas; adjacent quoted strings form one member, trailing spaces are dropped, and the character set and
    /// collation attributes are kept in any accepted spelling.
    /// </summary>
    [Theory]
    [InlineData("enum('a','bcd')", 3, null, null)]
    [InlineData("set('a','bcd')", 5, null, null)]
    [InlineData("enum('ab' 'cd')", 4, null, null)]
    [InlineData("enum(\"ab\",'c')", 2, null, null)]
    [InlineData("enum('ab  ','c')", 2, null, null)]
    [InlineData("enum('a') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin", 1, "utf8mb4", "utf8mb4_bin")]
    [InlineData("enum('a') charset=latin1", 1, "latin1", null)]
    [InlineData("enum('a') COLLATE utf8mb4_bin COLLATE UTF8MB4_BIN", 1, null, "utf8mb4_bin")]
    [InlineData("enum('a') CHARSET utf8mb4 CHARACTER SET UTF8MB4", 1, "utf8mb4", null)]
    public void TryRead_FiniteDeclaration_ReadsItsWidestValueAndCharacterDomain(
        string storeType,
        int maximum,
        string? characterSet,
        string? collation
    )
    {
        // Act
        var read = MySqlGraphFiniteTextFacetReader.TryRead(storeType, out var facet);

        // Assert
        Assert.True(read);
        Assert.Equal(maximum, facet.MaximumCharacters);
        Assert.Equal(characterSet, facet.DeclaredCharacterSet, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(collation, facet.DeclaredCollation, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A backslash escape is one character with backslash escapes and two characters under NO_BACKSLASH_ESCAPES; the
    /// declaration is read with the larger width because the session mode is not known while the model is built.
    /// </summary>
    [Fact]
    public void TryRead_BackslashInMember_UsesTheWiderOfBothEscapeModes()
    {
        // Act
        var read = MySqlGraphFiniteTextFacetReader.TryRead("enum('a\\nb')", out var facet);

        // Assert
        Assert.True(read);
        Assert.Equal(4, facet.MaximumCharacters);
    }

    /// <summary>
    /// Another type, an unclosed or empty member list, conflicting or incomplete attributes and unknown attributes are
    /// not a finite declaration.
    /// </summary>
    [Theory]
    [InlineData("varchar(10)")]
    [InlineData("enum('a'")]
    [InlineData("enum()")]
    [InlineData("enum('a',)")]
    [InlineData("enum('a') COLLATE utf8mb4_bin COLLATE utf8mb4_unicode_ci")]
    [InlineData("enum('a') CHARSET utf8mb4 CHARSET latin1")]
    [InlineData("enum('a') CHARACTER utf8mb4")]
    [InlineData("enum('a') COLLATE")]
    [InlineData("enum('a') DEFAULT 'a'")]
    public void TryRead_InvalidDeclaration_IsRejected(
        string storeType
    )
    {
        // Act
        var read = MySqlGraphFiniteTextFacetReader.TryRead(storeType, out _);

        // Assert
        Assert.False(read);
    }

    /// <summary>
    /// The catalog form has single-quoted members only and no attributes; it reports its kind and member count within
    /// the native maximum of 64 SET members.
    /// </summary>
    [Theory]
    [InlineData("enum('a','b','c')", true, false, 3)]
    [InlineData("set('a','b')", true, true, 2)]
    [InlineData("enum(\"a\")", false, false, 0)]
    [InlineData("enum('a') CHARACTER SET utf8mb4", false, false, 1)]
    public void TryReadCatalog_CatalogDeclaration_ReadsKindAndCount(
        string declaration,
        bool valid,
        bool set,
        int count
    )
    {
        // Act
        var read = MySqlGraphFiniteTextFacetReader.TryReadCatalog(declaration, out var actualSet, out var actualCount);

        // Assert
        Assert.Equal(valid, read);
        if (valid)
        {
            Assert.Equal(set, actualSet);
            Assert.Equal(count, actualCount);
        }
    }

    /// <summary>A SET catalog declaration with more than 64 members exceeds the native SET limit.</summary>
    [Fact]
    public void TryReadCatalog_SetWithSixtyFiveMembers_IsRejected()
    {
        // Arrange
        var members = string.Join(
            ',',
            Enumerable
                .Range(0, 65)
                .Select(index => "'m" + index.ToString(CultureInfo.InvariantCulture) + "'"));

        // Act
        var read = MySqlGraphFiniteTextFacetReader.TryReadCatalog("set(" + members + ")", out _, out var count);

        // Assert
        Assert.False(read);
        Assert.Equal(65, count);
    }

    /// <summary>
    /// A declaration matches complete native member values regardless of how it spells them, but not another member
    /// order, another member value or another finite kind.
    /// </summary>
    [Theory]
    [InlineData("enum('a','b')", false, new[] { "a", "b" }, true)]
    [InlineData("enum(\"a\",'b' '')", false, new[] { "a", "b" }, true)]
    [InlineData("enum('a  ','b')", false, new[] { "a", "b" }, true)]
    [InlineData("enum('a','b')", false, new[] { "b", "a" }, false)]
    [InlineData("enum('a','b')", false, new[] { "a", "c" }, false)]
    [InlineData("enum('a','b')", false, new[] { "a" }, false)]
    [InlineData("enum('a','b')", true, new[] { "a", "b" }, false)]
    public void EquivalentMembers_Declaration_MatchesOnlyTheSameNativeMembers(
        string declaration,
        bool set,
        string[] members,
        bool equivalent
    )
    {
        // Act
        var actual = MySqlGraphFiniteTextFacetReader.EquivalentMembers(declaration, set, members);

        // Assert
        Assert.Equal(equivalent, actual);
    }
}
