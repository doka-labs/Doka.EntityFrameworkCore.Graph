namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofSaveTests
{
    /// <summary>
    /// When a Host save fails in the database and EF's swallowed rollback to its own savepoint also fails, the save
    /// reports the database failure as primary and keeps the savepoint failure as cleanup evidence.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_FailedSaveAndFailedSavepointRollback_KeepsTheCleanupEvidence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        var savepoint = new FailingSavepointRollback();
        await using var context = CreateLeadingInterceptorContext(database, savepoint);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeAccessRule
            {
                Id = 1,
                GraphId = 7,
                NodeId = 11,
                TenantId = 7,
            });

        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken));

        var cleanup = GraphFailures.Inspect(failure!)
                ?.CleanupFailures
            ?? [];

        var current = context.Database.CurrentTransaction;
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.IsType<DbUpdateException>(failure);
        Assert.NotEqual(0, savepoint.Calls);
        Assert.Equal(savepoint.Calls, cleanup.Count);
        Assert.All(cleanup, item => Assert.Equal("The Host savepoint rollback failed.", item.Message));
        Assert.Same(transaction, current);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Graph's transaction bridge must stay the last transaction interceptor, so the Host interceptor is added
    // before the provider configuration appends the bridge.
    private static NativeContext CreateLeadingInterceptorContext(
        NativeDatabase database,
        IInterceptor host
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        options.AddInterceptors(host);
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider => provider.UseGraphs());

        var context = new NativeContext(options.Options)
        {
            Configuration = model => GraphHostSaveTestModel.Configure(model, combined: false),
            UseAccessRuleFilter = true,
            TenantId = 7,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    /// <summary>A Host transaction interceptor whose savepoint rollback fails.</summary>
    private sealed class FailingSavepointRollback : DbTransactionInterceptor
    {
        internal int Calls { get; private set; }

        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            Calls++;

            throw new InvalidOperationException("The Host savepoint rollback failed.");
        }
    }
}
