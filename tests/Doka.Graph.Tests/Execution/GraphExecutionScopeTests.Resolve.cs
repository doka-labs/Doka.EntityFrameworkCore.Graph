namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Theory]
    [MemberData(nameof(ResolutionCases))]
    public void Resolve_Call_DefaultsAndHardCapsResolveIndependently(
        GraphBudgetKind dimension,
        long? call,
        long? defaults,
        long? hardCap,
        long? expected
    )
    {
        // Arrange
        var requested = OptionsFor(dimension, call);
        var hostDefaults = OptionsFor(dimension, defaults);
        var hardLimits = OptionsFor(dimension, hardCap);

        // Act
        var result = GraphQueryOptions.Resolve(requested, hostDefaults, hardLimits);

        // Assert
        Assert.Equal(expected, ReadLimit(result, dimension));
    }

    [Fact]
    public void Resolve_DifferentDimensions_DoNotReplaceEachOther()
    {
        // Arrange
        var call = new GraphQueryOptions { MaxExaminedTransitions = 20 };
        var defaults = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(30),
            MaxExaminedTransitions = 7,
            MaxRetainedSearchStates = 8,
        };

        var hardLimits = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(10),
            MaxExaminedTransitions = 12,
        };

        // Act
        var result = GraphQueryOptions.Resolve(call, defaults, hardLimits);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(10), result.MaxElapsedTime);
        Assert.Equal(12, result.MaxExaminedTransitions);
        Assert.Equal(8, result.MaxRetainedSearchStates);
    }

    [Fact]
    public void Resolve_NoConfiguration_InventsNoNumericLimit()
    {
        // Arrange
        GraphQueryOptions? call = null;

        // Act
        var result = GraphQueryOptions.Resolve(call);

        // Assert
        Assert.Null(result.MaxElapsedTime);
        Assert.Null(result.MaxExaminedTransitions);
        Assert.Null(result.MaxRetainedSearchStates);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void Resolve_ResolvingOneDimension_LeavesEveryOtherDimensionAbsent(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var options = OptionsFor(dimension, 7);

        // Act
        var result = GraphQueryOptions.Resolve(options);

        // Assert
        Assert.Equal(
            dimension is GraphBudgetKind.ElapsedTime
                ? TimeSpan.FromTicks(7)
                : null,
            result.MaxElapsedTime);

        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 7L
                : null,
            result.MaxExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 7L
                : null,
            result.MaxRetainedSearchStates);
    }

    [Theory]
    [InlineData(0, GraphBudgetKind.ElapsedTime)]
    [InlineData(0, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(0, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(1, GraphBudgetKind.ElapsedTime)]
    [InlineData(1, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(1, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(2, GraphBudgetKind.ElapsedTime)]
    [InlineData(2, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(2, GraphBudgetKind.RetainedSearchStates)]
    public void Resolve_InvalidValues_AreRejectedInEveryConfigurationRole(
        int role,
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var invalid = OptionsFor(dimension, -1);
        var call = role == 0
            ? invalid
            : null;

        var defaults = role == 1
            ? invalid
            : null;

        var hardLimits = role == 2
            ? invalid
            : null;

        // Act
        var error = Record.Exception(() => GraphQueryOptions.Resolve(call, defaults, hardLimits));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(ParameterFor(dimension), failure.ParamName);
    }

    [Fact]
    public void Resolve_ACall_OverrideDoesNotHideInvalidHostConfiguration()
    {
        // Arrange
        var call = new GraphQueryOptions { MaxExaminedTransitions = 2 };
        var defaults = new GraphQueryOptions { MaxExaminedTransitions = -1 };

        // Act
        var error = Record.Exception(() => GraphQueryOptions.Resolve(call, defaults));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
