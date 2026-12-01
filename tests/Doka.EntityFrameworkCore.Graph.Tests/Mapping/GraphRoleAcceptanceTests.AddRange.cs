namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    [Fact]
    public void AddRange_AGlobalHostProjection_CanBeSharedByParticipationRowsInTwoGraphs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureFamily);
        var user = new FamilyUser
        {
            Id = new PersonId(Guid.NewGuid()),
            DisplayName = "Shared host user",
        };

        var firstFamily = new FamilyId(Guid.NewGuid());
        var secondFamily = new FamilyId(Guid.NewGuid());
        var first = new FamilyMember
        {
            FamilyTreeId = firstFamily,
            UserId = user.Id,
            User = user,
        };

        var second = new FamilyMember
        {
            FamilyTreeId = secondFamily,
            UserId = user.Id,
            User = user,
        };

        // Act
        context.AddRange(first, second);
        var descriptor = OfflineModelFixture.Descriptor<FamilyGraph>(context);
        var participation = OfflineModelFixture.Source<FamilyMember>(descriptor);
        var projection = participation
            .Metadata
            .GetForeignKeys()
            .Single(key =>
                key.PrincipalEntityType.ClrType == typeof(FamilyUser));

        // Assert
        Assert.Equal(
            2,
            context
                .ChangeTracker
                .Entries<FamilyMember>()
                .Count());

        Assert.Single(context.ChangeTracker.Entries<FamilyUser>());
        Assert.NotEqual(first.FamilyTreeId, second.FamilyTreeId);
        Assert.Same(first.User, second.User);
        Assert.Equal(s_namesUserId, projection.Properties.Select(property => property.Name));
        Assert.Equal(s_namesId, projection.PrincipalKey.Properties.Select(property => property.Name));
        Assert.Contains(
            participation.Roles,
            role => role.Kind == GraphRoleKind.EntityProjection
                && role.ValueType == typeof(FamilyUser));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
