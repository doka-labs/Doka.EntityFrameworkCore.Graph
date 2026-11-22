namespace Doka.Graph.Tests;

public sealed class GraphRecurringDurationTemplateTests
{
    [Fact]
    public void Create_Template_RetainsAPrototypeThatOrdinaryPreparationOmits()
    {
        // Arrange
        GraphDurationSection[] sections =
            [new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(1))];

        // Act
        var template = GraphRecurringDurationTemplate.Create(sections, Utc(0));
        var ordinary = GraphDurationProfile.Create(sections);
        sections[0] = new GraphDurationSection.Constant(default, TimeSpan.FromTicks(9));

        // Assert
        Assert.Equal(0, ordinary.Count);
        Assert.Equal(1, template.Sections.Length);
        Assert.Null(template.Sections[0].Window.Start);
        Assert.Equal(Utc(0), template.Sections[0].Window.End);
        Assert.Equal(1, template.Sections[0].Function.Intercept);
    }

    [Fact]
    public void Create_SignedRawConstant_IsRetainedButOrdinaryEmptyConstantStillFails()
    {
        // Arrange
        GraphDurationSection[] sections =
            [new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(-1))];

        // Act
        var template = GraphRecurringDurationTemplate.Create(sections, Utc(0));
        var error = Record.Exception(() => GraphDurationProfile.Create(sections));

        // Assert
        Assert.Equal(-1, template.Sections[0].Function.Intercept);
        Assert.Equal(
            GraphDurationFailureReason.NegativeDuration,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);
    }

    [Fact]
    public void Create_Template_InterpretsEachStoredFieldOnce()
    {
        // Arrange
        var conversions = 0;
        var policy = new GraphTimePolicy(
            inputConverter: value =>
            {
                conversions++;

                return DateTime.SpecifyKind(value, DateTimeKind.Utc);
            });

        var start = new DateTime(10, DateTimeKind.Unspecified);
        var end = new DateTime(20, DateTimeKind.Unspecified);
        GraphDurationSection[] sections =
            [new GraphDurationSection.Affine(new GraphTimeWindow(start, end), TimeSpan.FromTicks(2), start, 1, 2)];

        // Act
        var template = GraphRecurringDurationTemplate.Create(sections, start, policy);

        // Assert
        Assert.Equal(4, conversions);
        Assert.Equal(10, template.TemplateAnchorTicks);
        Assert.Equal(Utc(10), template.Sections[0].Window.Start);
    }

    internal static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
