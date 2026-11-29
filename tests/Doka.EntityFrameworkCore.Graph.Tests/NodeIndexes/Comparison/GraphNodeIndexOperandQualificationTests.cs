namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks supplied ordered operands against their actual native provider representation.</summary>
public sealed partial class GraphNodeIndexOperandQualificationTests
{
    /// <summary>Rejects SQLite numeric NaN consistently before either process or database boundary execution.</summary>
    [Theory]
    [InlineData(false, "double")]
    [InlineData(true, "double")]
    [InlineData(false, "single")]
    [InlineData(true, "single")]
    [InlineData(false, "nullable-double")]
    [InlineData(true, "nullable-double")]
    [InlineData(false, "nullable-single")]
    [InlineData(true, "nullable-single")]
    public async Task BoundaryFailureAsync_UnrepresentableNumericNaN_IsRejected(
        bool database,
        string representation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);

        // Act
        var failure = representation switch
        {
            "double" => await BoundaryFailureAsync(fixture, "double", double.NaN, cancellationToken),
            "single" => await BoundaryFailureAsync(fixture, "single", float.NaN, cancellationToken),
            "nullable-double" => await BoundaryFailureAsync<double?>(
                fixture,
                "nullable-double",
                double.NaN,
                cancellationToken),
            "nullable-single" => await BoundaryFailureAsync<float?>(
                fixture,
                "nullable-single",
                float.NaN,
                cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(representation)),
        };

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>Preserves SQLite's representable infinities instead of rejecting every nonfinite CLR value.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LowerBoundAsync_RepresentableInfinities_KeepTheirNativeOrder(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        using var snapshot = await fixture
            .Graph
            .OrderedIndex<double>("double")
            .RefreshAsync(cancellationToken);

        // Act
        var positive = await snapshot.LowerBoundAsync(double.PositiveInfinity, cancellationToken);
        var negative = await snapshot.LowerBoundAsync(double.NegativeInfinity, cancellationToken);
        var count = await snapshot
            .Range(double.NegativeInfinity, true, double.PositiveInfinity, true, false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Null(positive);
        Assert.Equal(1, negative?.Reference.Key);
        Assert.Equal(3, count);
    }

    /// <summary>Preserves an explicitly ordered nullable null independently from rejected numeric NaN.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LowerBoundAsync_ExplicitNullableNull_RemainsAValidOperand(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        using var snapshot = await fixture
            .Graph
            .OrderedIndex<double?>("nullable-double")
            .RefreshAsync(cancellationToken);

        // Act
        var first = await snapshot.LowerBoundAsync(null, cancellationToken);
        var count = await snapshot
            .Find(null)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, first?.Reference.Key);
        Assert.Equal(1, count);
    }

    /// <summary>A deliberate model-to-text converter keeps a representable NaN text operand usable.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LowerBoundAsync_ExplicitTextConversion_IsAppliedBeforeOperandValidation(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        using var snapshot = await fixture
            .Graph
            .OrderedIndex<double>("converted")
            .RefreshAsync(cancellationToken);

        // Act
        var result = await snapshot.LowerBoundAsync(double.NaN, cancellationToken);

        // Assert
        Assert.Null(result);
    }

    /// <summary>Uses numeric decimal boundaries consistently with EF Core 10's native decimal ordering.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LowerBoundAsync_DecimalBoundary_MatchesNativeNumericOrder(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        using var snapshot = await fixture
            .Graph
            .OrderedIndex<decimal>("decimal")
            .RefreshAsync(cancellationToken);

        // Act
        var result = await snapshot.LowerBoundAsync(5m, cancellationToken);
        var upper = await snapshot.UpperBoundAsync(2m, cancellationToken);
        var count = await snapshot
            .Range(-2m, true, 10m, true, false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3, result?.Reference.Key);
        Assert.Equal(3, upper?.Reference.Key);
        Assert.Equal(3, count);
    }

    /// <summary>Reports known unsupported native provider types without opening a database connection.</summary>
    [Theory]
    [InlineData(false, "offset")]
    [InlineData(true, "offset")]
    [InlineData(false, "duration")]
    [InlineData(true, "duration")]
    [InlineData(false, "unsigned")]
    [InlineData(true, "unsigned")]
    public void InspectSupport_KnownUnsupportedNativeTypes_AreReportedFromMetadata(
        bool database,
        string index
    )
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Fixture.CreateContext(connection, database);
        var graph = context
            .Graph<OperandGraph>()
            .InGraph(1);

        // Act
        var support = index switch
        {
            "offset" => graph
                .OrderedIndex<DateTimeOffset>(index)
                .InspectSupport(GraphNodeIndexOperation.Refresh),
            "duration" => graph
                .OrderedIndex<TimeSpan>(index)
                .InspectSupport(GraphNodeIndexOperation.Refresh),
            "unsigned" => graph
                .OrderedIndex<ulong>(index)
                .InspectSupport(GraphNodeIndexOperation.Refresh),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    private static async Task<Exception?> BoundaryFailureAsync<T>(
        Fixture fixture,
        string index,
        T key,
        CancellationToken cancellationToken
    )
    {
        using var snapshot = await fixture
            .Graph
            .OrderedIndex<T>(index)
            .RefreshAsync(cancellationToken);

        return await Record.ExceptionAsync(async () => await snapshot.LowerBoundAsync(key, cancellationToken));
    }
}
