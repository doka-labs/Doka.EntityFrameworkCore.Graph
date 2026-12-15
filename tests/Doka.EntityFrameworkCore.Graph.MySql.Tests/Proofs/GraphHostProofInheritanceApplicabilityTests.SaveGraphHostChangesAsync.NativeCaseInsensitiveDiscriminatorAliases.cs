namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Native discriminator aliases cannot be dismissed by CLR subtype or ordinal label equality.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_NativeCaseInsensitiveDiscriminatorAliases_KeepEveryAffectedProofDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureAliasTph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerA` (`Id`,`Version`,`Incarnation`) VALUES (7,'A-initial',1001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerB` (`Id`,`Version`,`Incarnation`) VALUES (7,'B-initial',2001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualTphRows` (`Id`,`GraphId`,`Enabled`,`RowKind`) VALUES (11,7,1,'A')""",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var row = await context
            .Set<SourceA>()
            .SingleAsync(cancellationToken);

        var beforeB = await context
            .Set<SourceB>()
            .AnyAsync(value => value.Id == 11 && value.Enabled, cancellationToken);

        var owner = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        row.Enabled = false;
        owner.Version = "A-host-successor";
        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        var actualA = await context
            .Set<SourceA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerA = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerB = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(beforeB);
        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.Equal(TaskStatus.RanToCompletion, completedHost.Status);
        Assert.Equal(2, hostResult);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.True(actualA.Enabled);
        Assert.Equal("A-initial", actualOwnerA.Version);
        Assert.Equal("B-initial", actualOwnerB.Version);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
