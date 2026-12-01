namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public void FromTicks_TranslationCertificate_CoversTheCompleteDefinitionAndPermitsRelativeVisitConstraints()
    {
        // Arrange
        var nodes = new[]
        {
            Node("S", minimumTransfer: TimeSpan.FromTicks(3)), Node("T", maximumStay: TimeSpan.FromTicks(3)),
        };

        // Act
        var source = new GraphJourneyReadSourceFixture<string>(
            nodes,
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        // Assert
        Assert.True(source.IsTimeTranslationInvariant);
        Assert.Equal(0, source.JourneyReadCalls);
    }
}
