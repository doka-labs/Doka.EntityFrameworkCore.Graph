namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects the physical endpoint decoder independently of shared row composition.</summary>
internal interface IGraphAdjacencyEndpointValues : IGraphAdjacencyRowValues
{
    /// <summary>Gets the backend-qualified decoder for this node and the requested endpoint side.</summary>
    GraphAdjacencyEndpointWitnessDescriptor Endpoint(
        GraphAdjacencyEndpointSide side
    );
}
