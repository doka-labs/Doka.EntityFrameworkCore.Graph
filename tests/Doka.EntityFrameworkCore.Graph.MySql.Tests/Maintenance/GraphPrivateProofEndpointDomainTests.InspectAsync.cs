namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofEndpointDomainTests
{
    /// <summary>Preserves full source values when a reverse point cannot fit the opposite stored field.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InspectAsync_DirectUEndpointNativeEquality_PreservesObservedSourceFacets(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var endpoint = domain is "varchar"
            ? await ArrangeEndpointAsync<StringGraph>(
                resources,
                target,
                ConfigureString,
                "short",
                new string('x', 40),
                new string('x', 32),
                cancellationToken)
            : await ArrangeEndpointAsync<DecimalGraph>(
                resources,
                target,
                ConfigureDecimal,
                1.12m,
                1.123m,
                1.12m,
                cancellationToken);

        // Act
        var forward = await CountAsync(
            endpoint.Context,
            endpoint.Binding,
            endpoint.ForwardValues,
            endpoint.From,
            endpoint.First,
            endpoint.To,
            endpoint.Second,
            endpoint.StoredFrom,
            endpoint.StoredTo,
            cancellationToken);

        var reverse = await CountAsync(
            endpoint.Context,
            endpoint.Binding,
            endpoint.ForwardValues,
            endpoint.To,
            endpoint.Second,
            endpoint.From,
            endpoint.First,
            endpoint.StoredFrom,
            endpoint.StoredTo,
            cancellationToken);

        var control = await CountAsync(
            endpoint.Context,
            endpoint.Binding,
            endpoint.ForwardValues,
            endpoint.From,
            endpoint.NarrowedControl,
            endpoint.From,
            endpoint.First,
            endpoint.StoredFrom,
            endpoint.StoredTo,
            cancellationToken);

        // Assert
        AssertEndpointCounts(endpoint, forward, reverse, control);
    }
}
