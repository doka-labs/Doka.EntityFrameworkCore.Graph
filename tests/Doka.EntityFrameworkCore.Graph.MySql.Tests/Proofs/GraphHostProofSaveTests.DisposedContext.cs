namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofSaveTests
{
    /// <summary>
    /// A Host save callback that disposes its own context while Graph still holds the save's native participation
    /// fails the save; the Host removal is not persisted and Graph leaves no reader open.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_CallbackDisposesTheContext_FailsAndReleasesTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                var saved = await context.SaveChangesAsync(callbackCancellationToken);
                await context.DisposeAsync();

                return saved;
            },
            cancellationToken));

        await using var oracle = database.CreateContext(tenant: 7);
        var rules = await oracle
            .Set<NativeAccessRule>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "The selected Host delegate did not complete its actual admitted persistence step.",
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Message);

        Assert.Equal(1, rules);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
