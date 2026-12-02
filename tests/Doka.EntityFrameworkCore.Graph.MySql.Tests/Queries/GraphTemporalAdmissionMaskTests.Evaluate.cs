namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalAdmissionMaskTests
{
    /// <summary>Prevents one alias from lending ordinary admission to a different temporal source.</summary>
    /// <param name="temporal">The accepted restricted endpoint bits.</param>
    /// <param name="restrictedSource">Ordinary source admission through a restricted mapping.</param>
    /// <param name="restrictedTarget">Ordinary target admission through a restricted mapping.</param>
    /// <param name="unrestrictedSource">Ordinary source admission through an unrestricted mapping.</param>
    /// <param name="unrestrictedTarget">Ordinary target admission through an unrestricted mapping.</param>
    /// <param name="expected">The independently allowed endpoint bits.</param>
    [Theory]
    [InlineData(0, true, true, false, false, 0)]
    [InlineData(0, true, false, false, true, 2)]
    [InlineData(1, true, true, false, false, 1)]
    [InlineData(2, true, true, false, false, 2)]
    [InlineData(0, false, false, true, true, 3)]
    [InlineData(3, false, true, true, false, 3)]
    public void Evaluate_RestrictedAndUnrestrictedAliases_KeepTheirOwnOrdinaryConditions(
        int temporal,
        bool restrictedSource,
        bool restrictedTarget,
        bool unrestrictedSource,
        bool unrestrictedTarget,
        int expected
    )
    {
        // Arrange
        var combined = MySqlGraphTemporalAdmissionQuery.Combine(
            Expression.Constant(temporal),
            Expression.Constant(restrictedSource),
            Expression.Constant(restrictedTarget),
            Expression.Constant(unrestrictedSource),
            Expression.Constant(unrestrictedTarget));

        var evaluate = Expression
            .Lambda<Func<int>>(combined)
            .Compile(preferInterpretation: true);

        // Act
        var actual = evaluate();

        // Assert
        Assert.Equal(expected, actual);
    }
}
