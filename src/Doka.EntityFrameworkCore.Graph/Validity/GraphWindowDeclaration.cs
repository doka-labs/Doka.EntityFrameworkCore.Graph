namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains explicit owner and range roles for one active window or exception row source.</summary>
internal sealed class GraphWindowDeclaration
{
    internal GraphSelection? NodeKey { get; set; }
    internal GraphSelection? EdgeKey { get; set; }
    internal GraphSelection? RuleKey { get; set; }
    internal GraphPropertySelection? Start { get; set; }
    internal GraphPropertySelection? End { get; set; }
    internal GraphWindowDeclaration Clone() => (GraphWindowDeclaration)MemberwiseClone();
}
