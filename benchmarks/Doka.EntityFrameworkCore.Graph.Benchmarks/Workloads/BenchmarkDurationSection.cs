namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class BenchmarkDurationSection
{
    public long Id { get; set; }
    public long GraphId { get; set; }
    public long EdgeId { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public GraphDurationSectionKind Kind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime Origin { get; set; }
    public long Change { get; set; }
    public long Elapsed { get; set; } = 1;
}
