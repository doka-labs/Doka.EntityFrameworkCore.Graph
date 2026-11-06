namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks pure complete-tuple grouping independently of native transport and catalog visibility.</summary>
public sealed class GraphNativeForeignKeyFactsTests
{
    /// <summary>Requires every ordered component and refuses duplicated or skipped native ordinals.</summary>
    [Fact]
    public void CompositeForeignKeysRequireCompleteOrderedNativeRows()
    {
        // Arrange
        var inventory = Create();

        // Act and assert
        Assert.False(inventory.Complete);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, inventory.Observe(Row(2)));
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.Accepted, inventory.Observe(Row(1)));
        Assert.False(inventory.Complete);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, inventory.Observe(Row(1)));
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.Accepted, inventory.Observe(Row(2)));
        Assert.True(inventory.Complete);
        Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, inventory.Observe(Row(2)));
        Assert.Equal(
            MySqlGraphNativeForeignKeyFacts.Agreement.UnknownConstraint,
            inventory.Observe(Row(1) with { Name = "Foreign" }));
    }

    /// <summary>Rejects drift of every relationship facet while retaining only the existing NO ACTION rule.</summary>
    [Fact]
    public void RelationshipAgreementRetainsSchemaColumnsActionsAndMatchMode()
    {
        // Arrange
        var valid = Row(1);
        var changed = new[]
        {
            valid with { Column = "Other" },
            valid with { PrincipalSchema = "Other" },
            valid with { PrincipalTable = "Other" },
            valid with { PrincipalColumn = "Other" },
            valid with { UpdateRule = "CASCADE" },
            valid with { DeleteRule = "SET NULL" },
            valid with { MatchOption = "FULL" },
            valid with { Position = 0 },
        };

        // Act and assert
        foreach (var row in changed)
        {
            var inventory = Create();
            Assert.Equal(MySqlGraphNativeForeignKeyFacts.Agreement.DifferentTuple, inventory.Observe(row));
            Assert.False(inventory.Complete);
        }

        Assert.Equal(
            MySqlGraphNativeForeignKeyFacts.Agreement.Accepted,
            Create()
                .Observe(valid with { UpdateRule = "NO ACTION" }));

        Assert.Equal("CASCADE", MySqlGraphNativeForeignKeyFacts.DeleteRule(DeleteBehavior.Cascade));
        Assert.Equal("SET NULL", MySqlGraphNativeForeignKeyFacts.DeleteRule(DeleteBehavior.SetNull));
        Assert.Equal("RESTRICT", MySqlGraphNativeForeignKeyFacts.DeleteRule(DeleteBehavior.ClientCascade));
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
