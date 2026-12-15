namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Initializes every existing actual private owner and preserves all already initialized stamps.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InitializePrivateProofsAsync_ExplicitInitialization_IsCompleteIdempotentAndReceiptOnly(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var initialized = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var before = await graph
            .Mutations()
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var actualStampHex = await NativeStampHexAsync(host, cancellationToken);
        var transportedStampHex = await host
            .Database
            .SqlQueryRaw<string>("SELECT HEX({0}) AS Value", before.State.Version.Value!)
            .SingleAsync(cancellationToken);

        var repeated = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var after = await graph
            .Mutations()
            .Node("ALPHA")
            .ReadVersionAsync(cancellationToken);

        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.VersionProofs,
                },
                cancellationToken);

        // Assert
        Assert.Equal(4L, initialized.InitializedOwners.Value);
        Assert.Equal(0L, initialized.ExistingOwners.Value);
        Assert.Equal(0L, repeated.InitializedOwners.Value);
        Assert.Equal(4L, repeated.ExistingOwners.Value);
        Assert.Equal(before.Export(), after.Export());
        Assert.Equal(actualStampHex, transportedStampHex);
        Assert.True(report.IsValid);
        Assert.Equal(GraphMaintenanceReadBasis.QualifiedWriteScope, initialized.Observation.Kind);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Compensates a real private insert and preserves its failure and usable Host scope.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InitializePrivateProofsAsync_InitializationFailureAfterActualPrivateInsert_RestoresCompletePrefix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var expected = new InvalidOperationException("Injected after actual private proof insertion.");
        var interceptor = new FailPrivateInsert(expected);
        await using var host = database.CreateContext(interceptor: interceptor);
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken));

        var nodes = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `VersionNodes`",
            cancellationToken);

        var proofs = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `VersionNodeProofs`",
            cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, interceptor.Effects);
        Assert.Equal(2, nodes);
        Assert.Equal(0, proofs);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(expected)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
