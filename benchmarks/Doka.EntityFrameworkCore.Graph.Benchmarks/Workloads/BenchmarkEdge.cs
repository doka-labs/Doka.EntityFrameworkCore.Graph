namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class BenchmarkEdge
{
    public long Id { get; set; }
    public long GraphId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public long LongCost { get; set; } = 1;
    public decimal DecimalCost { get; set; } = 1;
    public long SignedCost { get; set; } = 1;
    public decimal SignedDecimalCost { get; set; } = 1;
    public long DurationTicks { get; set; } = 20;
    public DateTime Start { get; set; } = GraphBenchmarkModel.Epoch;
    public DateTime End { get; set; } = GraphBenchmarkModel.Epoch.AddDays(1);
    public string Payload { get; set; } = "seed";
}
