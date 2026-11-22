namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks explicit test configuration and cancellation ownership without wallclock waits.</summary>
public sealed class GraphTestExecutionPolicyTests
{
    /// <summary>Absence, zero and finite values have an exact culture-independent interpretation.</summary>
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("  ", 0)]
    [InlineData("0", 0)]
    [InlineData("67", 67)]
    [InlineData(" 67 ", 67)]
    [InlineData("2147483647", int.MaxValue)]
    public void ParseSeconds_ValidSeconds_PreserveTheExplicitValue(
        string? text,
        int expected
    )
    {
        // Arrange
        const string variable = "fixture-setting";

        // Act
        var actual = GraphTestExecutionPolicy.ParseSeconds(text, variable);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>Invalid input fails clearly instead of silently restoring a hidden default.</summary>
    [Theory]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("1,5")]
    [InlineData("2147483648")]
    [InlineData("secret-value")]
    public void ParseSeconds_InvalidSeconds_ReportTheSettingWithoutEchoingItsValue(
        string text
    )
    {
        // Arrange
        const string variable = "fixture-setting";

        // Act
        var failure = Record.Exception(() =>
            GraphTestExecutionPolicy.ParseSeconds(text, variable));

        // Assert
        var argument = Assert.IsType<ArgumentException>(failure);
        Assert.Equal("value", argument.ParamName);
        Assert.Contains(variable, argument.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(text, argument.Message, StringComparison.Ordinal);
    }

    /// <summary>A watchdog cannot be configured outside the runtime timer's supported range.</summary>
    [Fact]
    public void ParseWatchdogSeconds_Watchdog_RejectsAnUnrepresentableTimer()
    {
        // Arrange
        const string text = "4294968";

        // Act
        var failure = Record.Exception(() => GraphTestExecutionPolicy.ParseWatchdogSeconds(text));

        // Assert
        var argument = Assert.IsType<ArgumentException>(failure);
        Assert.Equal("value", argument.ParamName);
        Assert.Contains(
            GraphTestExecutionPolicy.WatchdogTimeoutVariable,
            argument.Message,
            StringComparison.Ordinal);
    }

    /// <summary>Zero keeps manual cancellation available and propagates cancellation from the real caller.</summary>
    [Fact]
    public void Cancel_UnlimitedWatchdog_PreservesParentCancellation()
    {
        // Arrange
        using var parent = new CancellationTokenSource();
        using var watchdog = GraphTestExecutionPolicy.CreateWatchdog(0, parent.Token);

        // Act
        parent.Cancel();

        // Assert
        Assert.True(watchdog.IsCancellationRequested);
        Assert.True(parent.IsCancellationRequested);
    }

    /// <summary>Recovery cancellation is a different owner from an already canceled forward operation.</summary>
    [Fact]
    public void Cancel_IndependentWatchdog_DoesNotInheritForwardCancellation()
    {
        // Arrange
        using var forward = new CancellationTokenSource();
        using var cleanup = GraphTestExecutionPolicy.CreateWatchdog(0, CancellationToken.None);

        // Act
        forward.Cancel();

        // Assert
        Assert.True(forward.IsCancellationRequested);
        Assert.False(cleanup.IsCancellationRequested);
    }
}
