namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class CountedFamilyIdConverter : ValueConverter<FamilyId, Guid>
{
    public CountedFamilyIdConverter() : base(
        value => value.Value,
        value => FixedKeyReconstructionProbe.FromProvider(value)) { }
}
