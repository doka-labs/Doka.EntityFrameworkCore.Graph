namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryProofTests
{
    /// <summary>Does not let a first matching parent hide a second graph affected by the same child.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AMissingSuccessorInAnyMatchingParentDomain_RejectsTheWholeAuxiliarySave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope: false, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 11L, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .SingleAsync(value => value.Id == 7, cancellationToken);

        owner.Version = "first-domain-host-successor";
        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.Start = new DateTime(
            2026,
            1,
            2,
            0,
            0,
            0,
            DateTimeKind.Utc);

        // Act
        var failure = await Record.ExceptionAsync(()
            => context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken));

        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.Equal(new DateTime(2026, 1, 1), actual.Start);
        Assert.Equal(
            "initial-owned-by-host",
            stamps.Single(value => value.Id == 7)
                .Version);

        Assert.Equal(
            "other-initial-owned-by-host",
            stamps.Single(value => value.Id == 8)
                .Version);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
