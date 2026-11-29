namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks pure complete-tuple grouping independently of native transport and catalog visibility.</summary>
public sealed class GraphNativeForeignKeyFactsTests
{
    /// <summary>Requires every ordered component and refuses duplicated or skipped native ordinals.</summary>
    [Fact]
    public void Observe_CompositeForeignKeys_RequireCompleteOrderedNativeRows()
    {
        // Arrange
        var inventory = Create();

        // Act
        // WHY: The ordered state-transition sequence is one contract; check its captured states after all steps.
        var initiallyComplete = inventory.Complete;
        var skippedFirst = inventory.Observe(Row(2));
        var first = inventory.Observe(Row(1));
        var completeAfterFirst = inventory.Complete;
        var repeatedFirst = inventory.Observe(Row(1));
        var second = inventory.Observe(Row(2));
        var completeAfterSecond = inventory.Complete;
        var repeatedSecond = inventory.Observe(Row(2));
        var unknown = inventory.Observe(Row(1) with { Name = "Foreign" });

        // Assert
        Assert.False(initiallyComplete);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, skippedFirst);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.Accepted, first);
        Assert.False(completeAfterFirst);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, repeatedFirst);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.Accepted, second);
        Assert.True(completeAfterSecond);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, repeatedSecond);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.UnknownConstraint, unknown);
    }

    /// <summary>Rejects each independently changed relationship facet.</summary>
    /// <param name="facet">The actual native facet changed in this case.</param>
    [Theory]
    [InlineData("column")]
    [InlineData("schema")]
    [InlineData("table")]
    [InlineData("principal-column")]
    [InlineData("update")]
    [InlineData("delete")]
    [InlineData("match")]
    [InlineData("position")]
    public void Observe_RelationshipAgreement_RejectsChangedNativeFacets(
        string facet
    )
    {
        // Arrange
        var valid = Row(1);
        var changed = facet switch
        {
            "column" => valid with { Column = "Other" },
            "schema" => valid with { PrincipalSchema = "Other" },
            "table" => valid with { PrincipalTable = "Other" },
            "principal-column" => valid with { PrincipalColumn = "Other" },
            "update" => valid with { UpdateRule = "CASCADE" },
            "delete" => valid with { DeleteRule = "SET NULL" },
            "match" => valid with { MatchOption = "FULL" },
            "position" => valid with { Position = 0 },
            _ => throw new ArgumentOutOfRangeException(nameof(facet)),
        };

        var inventory = Create();

        // Act
        var agreement = inventory.Observe(changed);
        var complete = inventory.Complete;

        // Assert
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, agreement);
        Assert.False(complete);
    }

    /// <summary>Retains the existing equivalence between native NO ACTION and RESTRICT.</summary>
    [Fact]
    public void Observe_RelationshipAgreement_AcceptsTheExistingNoActionRule()
    {
        // Arrange
        var inventory = Create();
        var row = Row(1) with { UpdateRule = "NO ACTION" };

        // Act
        var agreement = inventory.Observe(row);

        // Assert
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.Accepted, agreement);
    }

    /// <summary>Maps each independently declared delete behavior to its native rule.</summary>
    /// <param name="behavior">The mapped host delete behavior.</param>
    /// <param name="expected">Its native relationship rule.</param>
    [Theory]
    [InlineData(DeleteBehavior.Cascade, "CASCADE")]
    [InlineData(DeleteBehavior.SetNull, "SET NULL")]
    [InlineData(DeleteBehavior.ClientCascade, "RESTRICT")]
    public void DeleteRule_DeleteBehavior_KeepsItsNativeRule(
        DeleteBehavior behavior,
        string expected
    )
    {
        // Arrange: The parameterized case supplies the declaration and expected native rule.

        // Act
        var actual = MySqlGraphNativeForeignKeyFacts.NativeDeleteRule(behavior);

        // Assert
        Assert.Equal(expected, actual);
    }

    private static MySqlGraphNativeForeignKeyFacts.Inventory Create() => new(
        new Dictionary<string, MySqlGraphNativeForeignKeyFacts.Expected>(StringComparer.Ordinal)
        {
            ["Owner"] = new(["Scope", "Id"], "Native", "Parents", ["Scope", "Id"], "CASCADE"),
        });

    private static MySqlGraphNativeForeignKeyFacts.Row Row(
        int position
    ) => new(
        "Owner",
        position,
        position == 1
            ? "Scope"
            : "Id",
        "Native",
        "Parents",
        position == 1
            ? "Scope"
            : "Id",
        "RESTRICT",
        "CASCADE",
        "NONE");
}
