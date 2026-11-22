namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves CHECK semantics and reservation ownership across a compiled native inventory.</summary>
public sealed class GraphCheckInventoryTests
{
    /// <summary>Retains lexical distinctions while accepting native quoting and generated-literal rewrites.</summary>
    [Theory]
    [InlineData("`Owner` <> 'a b'", "((`Owner` <> 'a b'))", false, false, true)]
    [InlineData("`Owner` <> 'a b'", "`Owner` <> 'ab'", false, false, false)]
    [InlineData("`Owner` = 1", "`Owner` = '1'", false, false, false)]
    [InlineData("`Owner` > 0", "`Owner` >= 0", false, false, false)]
    [InlineData("`Owner` /* trivia */ > 0", "`Owner` > 0", false, false, true)]
    [InlineData("`Owner` /*!100000 + 1 */ > 0", "`Owner` > 0", false, false, false)]
    [InlineData("\"Owner\" <> 'x'", "`Owner` <> 'x'", false, true, true)]
    [InlineData("`Owner` <> \"x\"", "`Owner` <> 'x'", false, false, true)]
    [InlineData("`Owner` <> 'a\\b'", "`Owner` <> 'a\\\\b'", true, false, true)]
    [InlineData("`Owner` <> 'a\\b'", "`Owner` <> 'ab'", true, false, false)]
    [InlineData(
        "`Owner` = CONVERT(X'6162' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
        "`Owner` = CONVERT(0x6162 USING utf8mb4) COLLATE utf8mb4_unicode_ci",
        false,
        false,
        true)]
    [InlineData(
        "`Owner` = CONVERT(X'6162' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
        "`Owner` = CONVERT(0x6162 USING utf8mb4) COLLATE utf8mb4_bin",
        false,
        false,
        false)]
    [InlineData("`Owner` > 0", "(`Owner` > 0", false, false, false)]
    public void Observe_PreparedPredicates_PreserveTheDeclaredRepresentation(
        string expected,
        string actual,
        bool noBackslashEscapes,
        bool ansiQuotes,
        bool accepted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 1000 }, cancellationToken);

        // Act
        bool matched;
        bool complete;

        using (var inventory = new MySqlGraphCheckGrammar.Inventory(
            [expected],
            noBackslashEscapes,
            ansiQuotes,
            new Dictionary<string, IProperty>(),
            execution,
            cancellationToken))
        {
            matched = inventory.Observe(actual);
            complete = inventory.Complete;
        }

        // Assert
        Assert.Equal(accepted, matched);
        Assert.Equal(accepted, complete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Matches independent constraints in catalog order without consuming a declaration twice.</summary>
    [Fact]
    public void Observe_CatalogPredicates_ConsumeDistinctDeclarations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 1000 }, cancellationToken);

        using var inventory = new MySqlGraphCheckGrammar.Inventory(
            ["`First` > 0", "`Second` > 0"],
            false,
            false,
            new Dictionary<string, IProperty>(),
            execution,
            cancellationToken);

        // Act
        var secondAccepted = inventory.Observe("((`Second` > 0))");
        var incomplete = inventory.Complete;
        var repeatedAccepted = inventory.Observe("`Second` > 0");
        var firstAccepted = inventory.Observe("`First` > 0");
        var complete = inventory.Complete;

        // Assert
        Assert.True(secondAccepted);
        Assert.False(incomplete);
        Assert.False(repeatedAccepted);
        Assert.True(firstAccepted);
        Assert.True(complete);
    }

    /// <summary>Separate constraints may intentionally declare identical expressions.</summary>
    [Fact]
    public void Observe_IdenticalDeclarations_StillRequireDistinctCatalogEntries()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 1000 }, cancellationToken);

        using var inventory = new MySqlGraphCheckGrammar.Inventory(
            ["`Owner` > 0", "`Owner` > 0"],
            false,
            false,
            new Dictionary<string, IProperty>(),
            execution,
            cancellationToken);

        // Act
        var firstAccepted = inventory.Observe("`Owner` > 0");
        var incomplete = inventory.Complete;
        var secondAccepted = inventory.Observe("((`Owner` > 0))");
        var complete = inventory.Complete;

        // Assert
        Assert.True(firstAccepted);
        Assert.False(incomplete);
        Assert.True(secondAccepted);
        Assert.True(complete);
    }

    /// <summary>A declaration normalized for an earlier catalog row remains available to its own row.</summary>
    [Fact]
    public void Observe_GeneratedFallback_ReusesUnconsumedDeclarationsAcrossCatalogRows()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 1000 }, cancellationToken);

        // Act
        bool secondAccepted;
        bool firstAccepted;
        bool complete;

        using (var inventory = new MySqlGraphCheckGrammar.Inventory(
            [
                "`Owner` = CONVERT(X'6162' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
                "`Owner` = CONVERT(X'6163' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            ],
            false,
            false,
            new Dictionary<string, IProperty>(),
            execution,
            cancellationToken))
        {
            secondAccepted = inventory.Observe(
                "`Owner` = CONVERT(0x6163 USING utf8mb4) COLLATE utf8mb4_unicode_ci");

            firstAccepted = inventory.Observe(
                "`Owner` = CONVERT(0x6162 USING utf8mb4) COLLATE utf8mb4_unicode_ci");

            complete = inventory.Complete;
        }

        // Assert
        Assert.True(secondAccepted);
        Assert.True(firstAccepted);
        Assert.True(complete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>An exhausted declaration budget releases every previously compiled predicate.</summary>
    [Fact]
    public void Constructor_FailedInventoryConstruction_ReleasesPartialState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 30 }, cancellationToken);

        // Act
        var failure = Record.Exception(() =>
        {
            using var inventory = new MySqlGraphCheckGrammar.Inventory(
                ["`First` > 0", "`Second` > 0", "`Third` > 0"],
                false,
                false,
                new Dictionary<string, IProperty>(),
                execution,
                cancellationToken);
        });

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>A failed observed-row reservation releases both transient and declared predicate state.</summary>
    [Fact]
    public void Observe_FailedCatalogPreparation_ReleasesBothOwners()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 20 }, cancellationToken);

        var inventory = new MySqlGraphCheckGrammar.Inventory(
            ["`Owner` > 0"],
            false,
            false,
            new Dictionary<string, IProperty>(),
            execution,
            cancellationToken);

        // Act
        var failure = Record.Exception(() =>
        {
            using (inventory)
            {
                inventory.Observe("`Owner` > 0");
            }
        });

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Cancellation during catalog observation is not interpreted as an unsupported predicate.</summary>
    [Fact]
    public void Observe_Cancellation_ReleasesThePreparedInventory()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellation.Token);

        var inventory = new MySqlGraphCheckGrammar.Inventory(
            ["`Owner` > 0"],
            false,
            false,
            new Dictionary<string, IProperty>(),
            execution,
            cancellation.Token);

        cancellation.Cancel();

        // Act
        var failure = Record.Exception(() =>
        {
            using (inventory)
            {
                inventory.Observe("`Owner` > 0");
            }
        });

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
