namespace Doka.Graph;

/// <summary>Distinguishes a proved path from a proved absence of any admissible structural route.</summary>
[PublicAPI]
public enum GraphPathOutcome
{
    /// <summary>A complete admissible path was found.</summary>
    Found,

    /// <summary>The completed search proved that no admissible route exists.</summary>
    NoRoute,
}

/// <summary>Carries a proved structural path outcome without using null to mean an unfinished search.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
[PublicAPI]
public sealed class GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Creates a proved result; a missing path is used only after a completed negative proof.</summary>
    internal GraphPathResult(
        GraphPath<TGraphKey, TNodeKey, TEdgeKey>? path
    )
    {
        Path = path;
        Outcome = path is null
            ? GraphPathOutcome.NoRoute
            : GraphPathOutcome.Found;
    }

    /// <summary>Gets the proved outcome.</summary>
    public GraphPathOutcome Outcome { get; }

    /// <summary>Gets the owned path for Found, or null for a proved NoRoute outcome.</summary>
    public GraphPath<TGraphKey, TNodeKey, TEdgeKey>? Path { get; }
}
