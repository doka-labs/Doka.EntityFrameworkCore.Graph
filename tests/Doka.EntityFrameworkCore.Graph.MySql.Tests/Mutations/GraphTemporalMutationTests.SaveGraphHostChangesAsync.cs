namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task SaveGraphHostChangesAsync_HostWindowExtension_ChecksUnchangedProfileAndRollsBackActualSavedValues(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var row = await context
            .Set<Window>()
            .SingleAsync(cancellationToken);

        row.End = s_start.AddHours(3);

        // Act
        var failure = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(

            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChangesAsync,
            cancellationToken));

        var actual = await context
            .Set<Window>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(s_start.AddHours(2), GraphRelationalFeatureDecoding.StoredUtc(actual.End));
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task SaveGraphHostChangesAsync_HostNegativeSection_IsValidatedWithoutAdjacencyOrPrivateProofs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var row = await context
            .Set<Section>()
            .SingleAsync(cancellationToken);

        row.Duration = TimeSpan.FromTicks(-1);

        // Act
        var failure = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(

            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChangesAsync,
            cancellationToken));

        var actual = await context
            .Set<Section>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(TimeSpan.FromMinutes(1), actual.Duration);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
