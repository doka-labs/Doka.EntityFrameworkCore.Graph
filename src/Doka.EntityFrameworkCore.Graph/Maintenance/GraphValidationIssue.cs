namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes one retained finding without exporting Host payloads or raw database values.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphValidationIssue(
        GraphValidationCode code,
        GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey> target,
        string message
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Code = code;
        Target = target;
        Message = message;
    }

    /// <summary>Gets the stable machine-readable issue category.</summary>
    public GraphValidationCode Code { get; }

    /// <summary>Gets the complete typed issue address.</summary>
    public GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey> Target { get; }

    /// <summary>Gets a payload-free explanation of the violated rule.</summary>
    public string Message { get; }
}
