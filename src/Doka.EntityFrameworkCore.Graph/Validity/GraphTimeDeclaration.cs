namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains input interpretation and precision-loss policy for binding to shared time rules.</summary>
internal sealed class GraphTimeDeclaration
{
    internal ValueConverter<DateTime, DateTime>? ValueConverter { get; set; }
    internal Func<DateTime, DateTime>? InputConverter { get; set; }
    internal bool RejectPrecisionLoss { get; set; }
    internal GraphTimeDeclaration Clone() => (GraphTimeDeclaration)MemberwiseClone();
}
