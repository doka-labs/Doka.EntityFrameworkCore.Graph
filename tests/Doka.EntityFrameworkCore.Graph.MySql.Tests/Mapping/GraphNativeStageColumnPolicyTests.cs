namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Restricts installed scratch defaults to the exact unused fixed TIMESTAMP constant.</summary>
public sealed class GraphNativeStageColumnPolicyTests
{
    /// <summary>Accepts the original scalar and native quoted catalog renderings of the same constant.</summary>
    [Theory]
    [InlineData("2000-01-01 00:00:00", "")]
    [InlineData("'2000-01-01 00:00:00'", "")]
    [InlineData("'2000-01-01 00:00:00.000000'", "")]
    [InlineData("_utf8mb4\\'2000-01-01 00:00:00\\'", "DEFAULT_GENERATED")]
    [InlineData("_utf8mb4\\'2000-01-01 00:00:00.000000\\'", "DEFAULT_GENERATED")]
    public void MatchesNativeProducer_ExactFixedTimestampCatalog_DefaultsAreNotAutomaticProducers(
        string nativeDefault,
        string extra
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            cancellationToken);

        var column = Timestamp();

        // Act
        var accepted = MySqlGraphStageColumnPolicy.MatchesNativeProducer(
            column,
            nativeDefault,
            extra,
            string.Empty,
            execution,
            cancellationToken);

        // Assert
        Assert.True(accepted);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Rejects changed values, executable defaults and every unrelated value-producing facet.</summary>
    [Theory]
    [InlineData(null, "", "")]
    [InlineData("CURRENT_TIMESTAMP", "DEFAULT_GENERATED", "")]
    [InlineData("(CURRENT_TIMESTAMP())", "DEFAULT_GENERATED", "")]
    [InlineData("'2000-01-01 00:00:01'", "DEFAULT_GENERATED", "")]
    [InlineData("_utf8mb4\\'2000-01-01 00:00:00.000001\\'", "DEFAULT_GENERATED", "")]
    [InlineData("_utf8mb4\\'2000-01-01 00:00:00\\' + INTERVAL 1 SECOND", "DEFAULT_GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00' COLLATE utf8mb4_bin", "DEFAULT_GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00..0'", "DEFAULT_GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00", "DEFAULT_GENERATED", "")]
    [InlineData("_utf8mb4\\'2000-01-01 00:00:00", "DEFAULT_GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00.0000000'", "DEFAULT_GENERATED", "")]
    [InlineData("_latin1\\'2000-01-01 00:00:00\\'", "DEFAULT_GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00'", "DEFAULT_GENERATED on update CURRENT_TIMESTAMP", "")]
    [InlineData("'2000-01-01 00:00:00'", "auto_increment", "")]
    [InlineData("'2000-01-01 00:00:00'", "VIRTUAL GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00'", "STORED GENERATED", "")]
    [InlineData("'2000-01-01 00:00:00'", "NULL", "")]
    [InlineData("'2000-01-01 00:00:00'", "DEFAULT_GENERATED", "CURRENT_TIMESTAMP()")]
    public void MatchesNativeProducer_Other_DefaultsOrProducerFactsAreRejected(
        string? nativeDefault,
        string extra,
        string generation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            cancellationToken);

        var column = Timestamp();

        // Act
        var accepted = MySqlGraphStageColumnPolicy.MatchesNativeProducer(
            column,
            nativeDefault,
            extra,
            generation,
            execution,
            cancellationToken);

        // Assert
        Assert.False(accepted);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Does not lend a TIMESTAMP-specific default receipt to nullable or unrelated fields.</summary>
    [Theory]
    [InlineData("timestamp", true)]
    [InlineData("datetime", false)]
    [InlineData("bigint", false)]
    public void MatchesNativeProducer_FixedTimestampReceipt_IsLimitedToTheRequiredNativeTimestamp(
        string type,
        bool nullable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var column = Timestamp() with
        {
            ColumnType = type,
            DataType = type,
            Nullable = nullable,
        };

        // Act
        var accepted = MySqlGraphStageColumnPolicy.MatchesNativeProducer(
            column,
            "_utf8mb4\\'2000-01-01 00:00:00\\'",
            "DEFAULT_GENERATED",
            string.Empty,
            execution,
            cancellationToken);

        // Assert
        Assert.False(accepted);
    }

    /// <summary>Keeps an exhausted retention budget visible instead of interpreting it as unknown SQL.</summary>
    [Fact]
    public void MatchesNativeProducer_CatalogDecoding_DoesNotSwallowARetentionBudgetFailure()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            cancellationToken);

        var column = Timestamp();

        // Act
        var failure = Record.Exception(() => MySqlGraphStageColumnPolicy.MatchesNativeProducer(
            column,
            "_utf8mb4\\'2000-01-01 00:00:00\\'",
            "DEFAULT_GENERATED",
            string.Empty,
            execution,
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Keeps cancellation visible instead of converting it into a rejected catalog literal.</summary>
    [Fact]
    public void MatchesNativeProducer_CatalogDecoding_DoesNotSwallowCancellation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellation.Token);
        var column = Timestamp();
        cancellation.Cancel();

        // Act
        var failure = Record.Exception(() => MySqlGraphStageColumnPolicy.MatchesNativeProducer(
            column,
            "_utf8mb4\\'2000-01-01 00:00:00\\'",
            "DEFAULT_GENERATED",
            string.Empty,
            execution,

            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
    }

    private static MySqlGraphNativeColumnFacts.Column Timestamp() => new(
        "timestamp(6)",
        "timestamp",
        false,
        null,
        null,
        null,
        null,
        null,
        6);
}
