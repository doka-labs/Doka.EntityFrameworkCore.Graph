namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Checks GX-FIFO-CONSTANT by requesting the stronger guarantee on a complete constant section.</summary>
    [Fact]
    public void Create_AConstantProfile_CarriesAProvedFifoGuarantee()
    {
        // Arrange
        GraphDurationSection[] sections =
            [new GraphDurationSection.Constant(new GraphTimeWindow(null, null), TimeSpan.FromTicks(5))];

        // Act
        var profile = GraphDurationProfile.Create(sections, requireFifo: true);
        var guaranteed = profile.RequireFifo();
        var actual = profile.GetDuration(Utc(Origin));

        // Assert
        Assert.True(profile.IsFifo);
        Assert.Same(profile, guaranteed);
        Assert.Equal(TimeSpan.FromTicks(5), actual);
    }
}
