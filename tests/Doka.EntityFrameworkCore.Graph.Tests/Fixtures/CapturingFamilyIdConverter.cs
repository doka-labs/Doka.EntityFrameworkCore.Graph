namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class CapturingFamilyIdConverter : ValueConverter<FamilyId, Guid>
{
    // WHY: EF Core creates this converter through HaveConversion<CapturingFamilyIdConverter>().
    // ReSharper disable once UnusedMember.Global
    public CapturingFamilyIdConverter() : this(
        CapturingConverterProbe.Current.Value
        ?? throw new InvalidOperationException("The capture probe was not configured.")) { }

    private CapturingFamilyIdConverter(
        MappingCaptureProbe probe
    ) : base(
        value => probe.Context.TenantId == 0
            ? value.Value
            : Guid.Empty,
        value => new FamilyId(value)) { }
}
