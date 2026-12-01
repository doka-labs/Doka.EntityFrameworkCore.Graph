namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains typed node and named-edge identities.</summary>
public sealed class FeatureGraph : GraphAccess<FeatureScope, string, string>
{
    /// <summary>Names the selected piecewise duration profile.</summary>
    public static GraphDurations Travel { get; } = new("travel");
}
