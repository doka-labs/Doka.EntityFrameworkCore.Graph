namespace Doka.Graph.Tests;

/// <summary>Checks scalar journey rules through their real node, edge and request consumers.</summary>
public sealed class GraphJourneyValueRulesTests
{
    /// <summary>Applies absence, zero and native duration bounds to every actual optional consumer.</summary>
    public static TheoryData<string, long?> AcceptedDurations { get; } = CreateAcceptedDurations();

    /// <summary>Preserves absence and explicit zero instead of choosing an implicit duration.</summary>
    [Theory]
    [MemberData(nameof(AcceptedDurations))]
    public void ValidateOptionalNonnegative_OptionalDurationConsumers_PreserveAbsenceZeroAndNativeLimits(
        string parameterName,
        long? ticks
    )
    {
        // Arrange
        TimeSpan? value = ticks is { } count
            ? TimeSpan.FromTicks(count)
            : null;

        // Act
        var scalarFailure = Record.Exception(() =>
            GraphJourneyValueRules.ValidateOptionalNonnegative(value, parameterName));

        var actual = ReadConsumer(parameterName, value);

        // Assert
        Assert.Null(scalarFailure);
        Assert.Equal(value, actual);
    }

    /// <summary>Retains the exact original parameter name when any optional duration is negative.</summary>
    [Theory]
    [InlineData("minimumTransfer")]
    [InlineData("maximumStay")]
    [InlineData("maximumWaitPerVisit")]
    [InlineData("maximumTotalWait")]
    public void ValidateOptionalNonnegative_OptionalDurationFailures_KeepTheConsumerParameterName(
        string parameterName
    )
    {
        // Arrange
        var value = TimeSpan.FromTicks(-1);

        // Act
        var scalar = Record.Exception(() =>
            GraphJourneyValueRules.ValidateOptionalNonnegative(value, parameterName));

        var consumer = Record.Exception(() => ReadConsumer(parameterName, value));

        // Assert
        Assert.Equal(
            parameterName,
            Assert.IsType<ArgumentOutOfRangeException>(scalar)
                .ParamName);

        Assert.Equal(
            parameterName,
            Assert.IsType<ArgumentOutOfRangeException>(consumer)
                .ParamName);
    }

    /// <summary>Preserves the node constructor's first-error ordering when both values are invalid.</summary>
    [Fact]
    public void Constructor_NodeDurationValidation_KeepsMinimumTransferBeforeMaximumStay()
    {
        // Arrange
        var negative = TimeSpan.FromTicks(-1);

        // Act
        var failure = Record.Exception(() => new GraphJourneyNodeFacts<int>(
            default,
            minimumTransfer: negative,
            maximumStay: negative));

        // Assert
        Assert.Equal(
            "minimumTransfer",
            Assert.IsType<ArgumentOutOfRangeException>(failure)
                .ParamName);
    }

    /// <summary>Preserves either supported selected rule in edge facts and a public request.</summary>
    [Theory]
    [InlineData(GraphEdgeAvailabilityRule.AtDeparture)]
    [InlineData(GraphEdgeAvailabilityRule.Throughout)]
    public void ValidateAvailabilityRule_SelectedAvailabilityRules_AreSharedWithoutChangingTheSelectedValue(
        GraphEdgeAvailabilityRule rule
    )
    {
        // Arrange
        var arc = new GraphArc<int, int>(
            2,
            9,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        // Act
        var scalar = Record.Exception(() =>
            GraphJourneyValueRules.ValidateAvailabilityRule(rule, "availabilityRule"));

        var edge = new GraphJourneyEdgeFacts<int, int>(arc, default, null, availabilityRule: rule);
        var request = Request(edgeAvailabilityRule: rule);

        // Assert
        Assert.Null(scalar);
        Assert.Equal(rule, edge.AvailabilityRule);
        Assert.Equal(rule, request.EdgeAvailabilityRule);
    }

    /// <summary>Leaves an absent edge override absent while retaining the public request's declared default.</summary>
    [Fact]
    public void Request_AbsentEdge_OverrideDoesNotBecomeASelectedRule()
    {
        // Arrange
        var arc = new GraphArc<int, int>(
            2,
            9,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        // Act
        var edge = new GraphJourneyEdgeFacts<int, int>(arc, default, null);
        var request = Request();

        // Assert
        Assert.Null(edge.AvailabilityRule);
        Assert.Equal(GraphEdgeAvailabilityRule.AtDeparture, request.EdgeAvailabilityRule);
    }

    /// <summary>Rejects unknown enum values with each existing consumer's own parameter name.</summary>
    [Theory]
    [InlineData(false, -1)]
    [InlineData(false, 2)]
    [InlineData(false, int.MaxValue)]
    [InlineData(true, -1)]
    [InlineData(true, 2)]
    [InlineData(true, int.MaxValue)]
    public void ValidateAvailabilityRule_InvalidAvailabilityRules_KeepExactConsumerParameterNames(
        bool request,
        int raw
    )
    {
        // Arrange
        var rule = (GraphEdgeAvailabilityRule)raw;
        var parameterName = request
            ? "edgeAvailabilityRule"
            : "availabilityRule";

        // Act
        var scalar = Record.Exception(() =>
            GraphJourneyValueRules.ValidateAvailabilityRule(rule, parameterName));

        var consumer = Record.Exception(() => ConstructAvailabilityConsumer(request, rule));

        // Assert
        Assert.Equal(
            parameterName,
            Assert.IsType<ArgumentOutOfRangeException>(scalar)
                .ParamName);

        Assert.Equal(
            parameterName,
            Assert.IsType<ArgumentOutOfRangeException>(consumer)
                .ParamName);
    }

    private static TheoryData<string, long?> CreateAcceptedDurations()
    {
        var data = new TheoryData<string, long?>();
        string[] parameters = ["minimumTransfer", "maximumStay", "maximumWaitPerVisit", "maximumTotalWait"];
        long?[] values = [null, 0, 1, long.MaxValue];

        foreach (var parameter in parameters)
        {
            foreach (var value in values)
            {
                data.Add(parameter, value);
            }
        }

        return data;
    }

    private static TimeSpan? ReadConsumer(
        string parameterName,
        TimeSpan? value
    ) => parameterName switch
    {
        "minimumTransfer" => new GraphJourneyNodeFacts<int>(default, minimumTransfer: value).MinimumTransfer,
        "maximumStay" => new GraphJourneyNodeFacts<int>(default, maximumStay: value).MaximumStay,
        "maximumWaitPerVisit" => Request(maximumWaitPerVisit: value)
            .MaximumWaitPerVisit,
        "maximumTotalWait" => Request(maximumTotalWait: value)
            .MaximumTotalWait,
        _ => throw new InvalidOperationException("The scalar duration fixture parameter is unknown."),
    };

    private static GraphJourneyRequest Request(
        TimeSpan? maximumWaitPerVisit = null,
        TimeSpan? maximumTotalWait = null,
        GraphEdgeAvailabilityRule edgeAvailabilityRule = GraphEdgeAvailabilityRule.AtDeparture
    ) => new(
        new DateTime(0, DateTimeKind.Utc),
        GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.Any,
        maximumWaitPerVisit,
        maximumTotalWait,
        edgeAvailabilityRule: edgeAvailabilityRule);

    private static void ConstructAvailabilityConsumer(
        bool request,
        GraphEdgeAvailabilityRule rule
    )
    {
        if (request)
        {
            _ = Request(edgeAvailabilityRule: rule);
        }
        else
        {
            var arc = new GraphArc<int, int>(
                2,
                9,
                EdgeKind.Directed,
                false,
                true,
                true,
                false);

            _ = new GraphJourneyEdgeFacts<int, int>(arc, default, null, availabilityRule: rule);
        }
    }
}
