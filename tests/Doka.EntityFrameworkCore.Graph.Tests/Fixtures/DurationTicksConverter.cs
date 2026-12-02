namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class DurationTicksConverter : ValueConverter<TimeSpan, long>
{
    public DurationTicksConverter() : base(value => value.Ticks, value => TimeSpan.FromTicks(value)) { }
}
