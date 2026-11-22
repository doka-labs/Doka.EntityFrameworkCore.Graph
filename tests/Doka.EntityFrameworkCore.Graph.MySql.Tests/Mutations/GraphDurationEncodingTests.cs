namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphDurationEncodingTests
{
    [Theory]
    [InlineData(1, 3)]
    [InlineData(-1, 3)]
    [InlineData(long.MinValue + 1, long.MaxValue)]
    public void Reference_ExactAffineReference_RoundTripsTheCanonicalFunction(
        long change,
        long elapsed
    )
    {
        // Arrange
        var start = new DateTime(
            2026,
            11,
            2,
            10,
            0,
            0,
            DateTimeKind.Utc);

        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(start, start.AddMinutes(1)),
                TimeSpan.FromHours(1),
                start,
                change,
                elapsed),
        ]);

        var function = profile.PreparedSections[0].Function;

        // Act
        var reference = GraphDurationEncoding.Reference(function, GraphTimePolicy.Microseconds);
        var restored = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Affine(
                profile.GetWindow(0),
                reference.Duration,
                reference.Origin,
                function.ChangeTicks,
                function.ElapsedTicks),
        ]);

        // Assert
        Assert.Equal(function, restored.PreparedSections[0].Function);
        Assert.Equal(0, reference.Origin.Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(profile.GetDuration(start.AddTicks(1)), restored.GetDuration(start.AddTicks(1)));
    }

    [Fact]
    public void Reference_HugeExactIntercept_DoesNotOverflowDuringModularReferenceRecovery()
    {
        // Arrange
        var origin = new DateTime(DateTime.MaxValue.Ticks - 100, DateTimeKind.Utc);
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(origin, null),
                TimeSpan.MaxValue,
                origin,
                -long.MaxValue,
                long.MaxValue - 1),
        ]);

        var function = profile.PreparedSections[0].Function;

        // Act
        var reference = GraphDurationEncoding.Reference(function, GraphTimePolicy.Ticks);
        var restored = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Affine(
                profile.GetWindow(0),
                reference.Duration,
                reference.Origin,
                function.ChangeTicks,
                function.ElapsedTicks),
        ]);

        // Assert
        Assert.Equal(function, restored.PreparedSections[0].Function);
        Assert.Equal(profile.GetDuration(origin), restored.GetDuration(origin));
    }
}
