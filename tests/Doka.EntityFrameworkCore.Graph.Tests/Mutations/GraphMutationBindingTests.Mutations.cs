namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public void Mutations_DescriptionAndInquiry_PreservePayloadGettersAndDoNotOpenConnections()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var values = new MutationProbeValues();

        // Act
        var writer = scope.Mutations();
        var addressed = writer
            .Edge(1, 2)
            .WithData(MutationForwardingFixture.Probe);

        var request = addressed.CreateAddRequest(new EdgeInput<long>(1, 2), values);
        var support = addressed.InspectSupport(GraphEdgeMutationOperation.Ensure);

        // Assert
        Assert.Same(values, request.Values);
        Assert.Equal(0, values.Reads);
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Empty(support.Requirements);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Mutations_MutationBinding_CapturesResolvedCallDefaultsAndHostLimitsWithoutStartingWork()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(
            graphOptions: options => options
                .QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 19,
                        MaxRetainedSearchStates = 17,
                    })
                .QueryLimits(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 13,
                        MaxElapsedTime = TimeSpan.FromSeconds(5),
                    }));

        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var call = new GraphQueryOptions
        {
            MaxExaminedTransitions = 7,
            MaxRetainedSearchStates = 23,
        };

        // Act
        var original = scope.Mutations()
            .Binding;

        var derived = scope
            .WithQueryOptions(call)
            .Mutations()
            .Binding;

        // Assert
        Assert.Equal(13, original.Options.MaxExaminedTransitions);
        Assert.Equal(17, original.Options.MaxRetainedSearchStates);
        Assert.Equal(7, derived.Options.MaxExaminedTransitions);
        Assert.Equal(23, derived.Options.MaxRetainedSearchStates);
        Assert.Equal(TimeSpan.FromSeconds(5), derived.Options.MaxElapsedTime);
        Assert.Same(original.Context, derived.Context);
        Assert.Equal(original.Graph, derived.Graph);
        Assert.Equal(0, fixture.Executor.Calls);
    }
}
