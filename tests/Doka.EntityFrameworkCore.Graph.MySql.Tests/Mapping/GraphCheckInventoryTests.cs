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
    [InlineData("`Owner` = 0x6162", "(`Owner` = 0x6162)", false, false, true)]
    [InlineData("`Owner` = 0x6162", "`Owner` = 0x6162", false, false, true)]
    [InlineData("`Owner` = 0x6162", "(`Owner` = 0x6163)", false, false, false)]
    [InlineData("`N` = 1e3", "(`N` = 1e3)", false, false, true)]
    [InlineData("`N` = 1e3", "(`N` = 1e4)", false, false, false)]
    [InlineData("`N` = 1.5E-3", "(`N` = 1.5E-3)", false, false, true)]
    [InlineData("`N` = 1.5E-3", "(`N` = 1.5E+3)", false, false, false)]
    [InlineData("`Owner` = char(97,98)", "(`Owner` = char(97,98))", false, false, true)]
    [InlineData("`Owner` = char(97,98)", "`Owner` = char(97,99)", false, false, false)]
    [InlineData("`Owner` = 0x6162", "(`Owner` = 0x)", false, false, false)]
    [InlineData("`N` = 1e3", "(`N` = 1e)", false, false, false)]
    [InlineData("`Owner` = char(97,98)", "(`Owner` = char 97)", false, false, false)]
    [InlineData("`Owner` = char(97,98)", "(`Owner` = char(97,256))", false, false, false)]
    [InlineData("`Owner` = char(97,98)", "(`Owner` = char(97,98)", false, false, false)]
    [InlineData(
        "`A` = 1 AND `B` = 2 OR `C` IS NOT NULL",
        "(((`A` = 1) and (`B` = 2)) or (`C` is not null))",
        false,
        false,
        true)]
    [InlineData("`A` = 1 AND `B` = 2 OR `C` IS NOT NULL", "`A` = 1 and `B` = 2 or `C` is not null", false, false, true)]
    [InlineData(
        "`A` = 1 AND `B` = 2 OR `C` IS NOT NULL",
        "((`A` = 1) and ((`B` = 2) or (`C` is not null)))",
        false,
        false,
        false)]
    [InlineData(
        "`A` = 1 AND `B` = 2 OR `C` IS NOT NULL",
        "`A` = 1 and (`B` = 2 or `C` is not null)",
        false,
        false,
        false)]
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
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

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

    /// <summary>
    /// Typed temporal literals, NULL, X'..' strings, COLLATE, at most two literal parentheses, signed numbers and
    /// nested CONVERT keep their exact representation; another literal kind, value, collation or charset and incomplete
    /// syntax are not the declared expression.
    /// </summary>
    [Theory]
    [InlineData("`D` = DATE '2026-01-01'", "(`D` = DATE '2026-01-01')", true)]
    [InlineData("`D` = DATE '2026-01-01'", "`D` = DATE '2026-01-02'", false)]
    [InlineData("`D` = DATE '2026-01-01'", "`D` = '2026-01-01'", false)]
    [InlineData("`T` = TIME '10:00:00'", "(`T` = TIME '10:00:00')", true)]
    [InlineData("`T` = TIME '10:00:00'", "`T` = TIMESTAMP '10:00:00'", false)]
    [InlineData("`S` = TIMESTAMP '2026-01-01 10:00:00'", "(`S` = TIMESTAMP '2026-01-01 10:00:00')", true)]
    [InlineData("`S` = TIMESTAMP '2026-01-01 10:00:00'", "`S` = DATE '2026-01-01 10:00:00'", false)]
    [InlineData("`A` = NULL", "(`A` = NULL)", true)]
    [InlineData("`A` = NULL", "`A` = 0", false)]
    [InlineData("`A` = NULL", "`A` IS NULL", false)]
    [InlineData("`O` = X'6162'", "(`O` = X'6162')", true)]
    [InlineData("`O` = X'6162'", "`O` = x'6162'", true)]
    [InlineData("`O` = X'6162'", "`O` = X'6163'", false)]
    [InlineData("`O` = X'6162'", "`O` = 0x6162", false)]
    [InlineData("`O` = X'6162'", "`O` = X'616'", false)]
    [InlineData("`O` = X'6162'", "`O` = X'6162", false)]
    [InlineData("`N` = ((1))", "`N` = ((1))", true)]
    [InlineData("`N` = 1", "`N` = ((1))", true)]
    [InlineData("`N` = 1", "`N` = (((1)))", false)]
    [InlineData("`N` = 1", "`N` = ((1)", false)]
    [InlineData("`N` = -1", "`N` = - 1", true)]
    [InlineData("`N` = -1", "`N` = -", false)]
    [InlineData("`N` = 1", "`N` = ", false)]
    [InlineData("`O` = 'a' COLLATE utf8mb4_bin", "(`O` = 'a' COLLATE utf8mb4_bin)", true)]
    [InlineData("`O` = 'a' COLLATE utf8mb4_bin", "`O` = 'a' COLLATE utf8mb4_unicode_ci", false)]
    [InlineData("`O` = 'a' COLLATE utf8mb4_bin", "`O` = 'a'", false)]
    [InlineData(
        "`O` = CONVERT(CONVERT(X'6162' USING binary) USING utf8mb4)",
        "(`O` = CONVERT(CONVERT(0x6162 USING binary) USING utf8mb4))",
        true)]
    [InlineData(
        "`O` = CONVERT(CONVERT(X'6162' USING binary) USING utf8mb4)",
        "`O` = CONVERT(X'6162' USING utf8mb4)",
        false)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "`O` = CONVERT X'6162' USING utf8mb4)", false)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "`O` = CONVERT(X'6162' utf8mb4)", false)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "`O` = CONVERT(X'6162' USING utf8mb4", false)]
    [InlineData(
        "`O` = CONVERT(X'6162' USING utf8mb4)",
        "`O` = CONVERT(CONVERT X'6162' USING binary) USING utf8mb4)",
        false)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "`O` = CONVERT('ab' USING utf8mb4)", false)]
    [InlineData("`O` = char(97 USING utf8mb4)", "`O` = char(97 USING utf8mb4", false)]
    [InlineData("`N` = 1.5", "(`N` = 1.5)", true)]
    [InlineData("`N` = 1.5", "`N` = 1.50", false)]
    [InlineData("`N` = +1", "(`N` = + 1)", true)]
    [InlineData("`N` = +1", "`N` = 1", false)]
    [InlineData("`N` = 0", "(`N` = 0)", true)]
    [InlineData("`O` = char(97)", "`O` = char(97,", false)]
    [InlineData("`O` = 0x6162", "(`O` = 0X6162)", true)]
    [InlineData("`N` = +1", "`N` = +", false)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "(`O` = CONVERT(0X6162 USING utf8mb4))", true)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "`O` = CONVERT(x6162 USING utf8mb4)", false)]
    [InlineData("`O` = CONVERT(X'6162' USING utf8mb4)", "`O` = CONVERT(0x616 USING utf8mb4)", false)]
    [InlineData("`O` = char(NULL USING utf8mb4)", "(`O` = char(NULL USING utf8mb4))", true)]
    [InlineData("`O` = char(NULL)", "(`O` = char(NULL))", true)]
    [InlineData("`O` = char(97 USING utf8mb4)", "(`O` = char(97 USING utf8mb4))", true)]
    [InlineData("`O` = char(97 USING utf8mb4)", "`O` = char(97)", false)]
    public void Observe_LiteralForms_PreserveTheDeclaredRepresentation(
        string expected,
        string actual,
        bool accepted
    ) => Observe_PreparedPredicates_PreserveTheDeclaredRepresentation(expected, actual, false, false, accepted);

    /// <summary>Matches independent constraints in catalog order without consuming a declaration twice.</summary>
    [Fact]
    public void Observe_CatalogPredicates_ConsumeDistinctDeclarations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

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
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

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
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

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
            secondAccepted = inventory.Observe("`Owner` = CONVERT(0x6163 USING utf8mb4) COLLATE utf8mb4_unicode_ci");

            firstAccepted = inventory.Observe("`Owner` = CONVERT(0x6162 USING utf8mb4) COLLATE utf8mb4_unicode_ci");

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
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 30 },
            cancellationToken);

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
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 20 },
            cancellationToken);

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
