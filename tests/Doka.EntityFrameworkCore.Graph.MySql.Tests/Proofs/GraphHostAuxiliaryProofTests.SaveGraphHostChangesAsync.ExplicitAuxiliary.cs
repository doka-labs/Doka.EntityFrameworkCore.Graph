namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryProofTests
{
    /// <summary>Persists the actual selected child effect under a genuine Host-owned opaque successor.</summary>
    [Theory]
    [MemberData(nameof(Families))]
    public async Task
        SaveGraphHostChangesAsync_ExplicitAuxiliary_SavesUseTheParentDomainAndVerifyTheActualSelectedEffect(
            string target,
            bool ownScope,
            string family
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .SingleAsync(cancellationToken);

        owner.Version = "successor-owned-by-host";

        switch (family)
        {
            case "window":
                (await context
                    .Set<AuxiliaryWindow>()
                    .SingleAsync(cancellationToken)).Start = new DateTime(
                    2026,
                    1,
                    2,
                    0,
                    0,
                    0,
                    DateTimeKind.Utc);

                break;
            case "recurrence":
                (await context
                    .Set<AuxiliaryRecurrence>()
                    .SingleAsync(cancellationToken)).PeriodTicks = TimeSpan.TicksPerDay * 2;

                break;
            case "duration":
                (await context
                    .Set<AuxiliaryDuration>()
                    .SingleAsync(cancellationToken)).Duration = TimeSpan.FromMinutes(2);

                break;
            default:
                throw new InvalidOperationException("The auxiliary native scenario is unknown.");
        }

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.Equal("successor-owned-by-host", actual.Version);
        Assert.Equal(1001L, actual.Incarnation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Closes both actual graph owners before moving a child, including an inherited scope.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task SaveGraphHostChangesAsync_AuxiliaryOwner_MovesProtectAndAdvanceBothActualCanonicalGraphDomains(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 22L, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var owners = await context
            .Set<AuxiliaryInstance>()
            .ToArrayAsync(cancellationToken);

        owners.Single(owner => owner.Id == 7)
            .Version = "old-domain-host-successor";

        owners.Single(owner => owner.Id == 8)
            .Version = "new-domain-host-successor";

        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.GraphId = 8;
        child.EdgeId = 22;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(3, saved);
        Assert.Equal(8L, actual.GraphId);
        Assert.Equal(22L, actual.EdgeId);
        Assert.Equal(
            "old-domain-host-successor",
            stamps.Single(owner => owner.Id == 7)
                .Version);

        Assert.Equal(
            "new-domain-host-successor",
            stamps.Single(owner => owner.Id == 8)
                .Version);

        Assert.Equal(
            1001L,
            stamps.Single(owner => owner.Id == 7)
                .Incarnation);

        Assert.Equal(
            2001L,
            stamps.Single(owner => owner.Id == 8)
                .Incarnation);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects a child move when the target domain lacks a real Host successor and restores the unit.
    /// </summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task SaveGraphHostChangesAsync_MissingTargetSuccessor_CannotPublishACrossDomainAuxiliaryMove(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 22L, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .SingleAsync(value => value.Id == 7, cancellationToken);

        owner.Version = "old-domain-host-successor";
        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.GraphId = 8;
        child.EdgeId = 22;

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

        Assert.Equal(7L, actual.GraphId);
        Assert.Equal(11L, actual.EdgeId);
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

    /// <summary>An actual complete owner absence does not invent a graph domain or require a fake stamp.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AnUnownedAuxiliaryRow_UsesRealNativeAbsenceWithoutMintingABaseline(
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
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofWindows` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`)
            VALUES (999,7,99,'2026-01-01','2026-01-03')
            """,
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(value => value.Id == 999, cancellationToken);

        child.Start = new DateTime(
            2026,
            1,
            2,
            0,
            0,
            0,
            DateTimeKind.Utc);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(value => value.Id == 999, cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(child.Start, actual.Start);
        Assert.Equal("initial-owned-by-host", owner.Version);
        Assert.Equal(1001L, owner.Incarnation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A nonunique cross-graph logical owner is resolved to every actual native domain.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_OneAuxiliaryOwner_CanRequireRealSuccessorsInMultipleGraphInstances(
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

        var owners = await context
            .Set<AuxiliaryInstance>()
            .ToArrayAsync(cancellationToken);

        owners.Single(owner => owner.Id == 7)
            .Version = "first-domain-host-successor";

        owners.Single(owner => owner.Id == 8)
            .Version = "second-domain-host-successor";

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
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(3, saved);
        Assert.Equal(11L, actual.EdgeId);
        Assert.Equal(child.Start, actual.Start);
        Assert.Equal(
            "first-domain-host-successor",
            stamps.Single(owner => owner.Id == 7)
                .Version);

        Assert.Equal(
            "second-domain-host-successor",
            stamps.Single(owner => owner.Id == 8)
                .Version);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
