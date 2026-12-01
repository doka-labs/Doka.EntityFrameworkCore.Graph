namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class FamilyIdConverter : ValueConverter<FamilyId, Guid>
{
    public FamilyIdConverter() : base(value => value.Value, value => new FamilyId(value)) { }
}
