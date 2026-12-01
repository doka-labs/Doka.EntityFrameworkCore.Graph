namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains exact constant or affine section roles without proving data-dependent FIFO or coverage.</summary>
internal sealed class GraphDurationRowDeclaration
{
    internal GraphSelection? EdgeKey { get; set; }
    internal GraphPropertySelection? Start { get; set; }
    internal GraphPropertySelection? End { get; set; }
    internal GraphPropertySelection? Kind { get; set; }
    internal GraphPropertySelection? BaseDuration { get; set; }
    internal GraphPropertySelection? Origin { get; set; }
    internal GraphPropertySelection? ChangeTicks { get; set; }
    internal GraphPropertySelection? ElapsedTicks { get; set; }
    internal GraphDurationRowDeclaration Clone() => (GraphDurationRowDeclaration)MemberwiseClone();
}
