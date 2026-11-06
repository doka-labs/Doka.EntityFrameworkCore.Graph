namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Gets an immutable lifecycle description for this complete graph instance.</summary>
    public GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey> Instance
    {
        get
        {
            Binding.Validate();

            return new GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey>(Binding);
        }
    }
}
