namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Proves the empty declared dependency range with real second-connection insertion attempts.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_EmptyDependencyRange_BlocksItsInsertWhileADisjointDomainCanProceed(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        await using var writerContext = database.CreateContext();

        // WHY: An opened native connection redacts credentials. The fixture's unopened
        // context retains its owned connection options without exposing or reconstructing secrets.
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string blockedInsert = "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (701,7)";

        // Act
        var blocked = await Record.ExceptionAsync(async () =>
            await ExecuteAsync(writer, blockedInsert, cancellationToken));

        var independent = await ExecuteAsync(
            writer,
            "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (901,9)",
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.CommitAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        var released = await ExecuteAsync(writer, blockedInsert, cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(1, independent);
        Assert.Equal(1, released);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
