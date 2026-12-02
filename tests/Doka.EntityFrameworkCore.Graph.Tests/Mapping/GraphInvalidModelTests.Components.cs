namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    /// <summary>Rejects case-folded member ambiguity before any component constructor can execute.</summary>
    [Fact]
    public void Components_CaseInsensitiveConstructorBinding_RequiresOneReadableMember()
    {
        // Arrange
        Expression<Func<PersonId, CaseFoldAmbiguousParts>> split = key => new CaseFoldAmbiguousParts(key.Value);
        Expression<Func<CaseFoldAmbiguousParts, PersonId>> compose = parts => new PersonId(parts.Id);

        // Act
        var failure = Record.Exception(() => GraphKey.Components(split, compose));

        // Assert
        var invalid = Assert.IsType<ArgumentException>(failure);
        Assert.Contains("ambiguous", invalid.Message, StringComparison.OrdinalIgnoreCase);
    }
}
