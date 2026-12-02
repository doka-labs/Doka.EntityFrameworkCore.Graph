namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class MembershipIdConverter : ValueConverter<MembershipId, Guid>
{
    public MembershipIdConverter() : base(value => value.Value, value => new MembershipId(value)) { }
}
