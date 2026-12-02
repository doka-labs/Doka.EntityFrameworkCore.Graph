namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Preserves native aliases and no-ops while rejecting stale proofs after real reinsertion.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EnsureAsync_ImportedEdgeProof_ChecksNativeAliasNoopStaleAndAba(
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

        byte[] exported;
        await using (var first = database.CreateContext())
        {
            await SeedAsync(first, cancellationToken);
            await using var firstTransaction = await first.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var graph = first
                .Graph<VersionGraph>()
                .InGraph(7L)
                .Structural();

            await graph
                .Maintenance()
                .InitializePrivateProofsAsync(cancellationToken);

            exported = (await graph
                .Mutations()
                .Edge(Key())
                .ReadVersionAsync(cancellationToken)).Export();

            await firstTransaction.CommitAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural()
            .Mutations();

        var imported = writer.ImportEdgeVersion(exported);
        Array.Clear(exported);

        // Act
        var noop = await writer
            .Edge(Key("ALPHA", "beta"))
            .IfVersion(imported)
            .EnsureAsync(new EdgeInput<string>("alpha", "BETA"), cancellationToken);

        var unchanged = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        await writer
            .Edge(Key())
            .IfVersion(imported)
            .RemoveAsync(cancellationToken);

        var staleAbsent = await Record.ExceptionAsync(() => writer
            .Edge(Key())
            .IfVersion(imported)
            .RemoveAsync(cancellationToken));

        await writer
            .Edge(Key())
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken);

        var recreated = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        var staleRecreated = await Record.ExceptionAsync(() => writer
            .Edge(Key())
            .IfVersion(imported)
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        var actual = await host
            .Set<VersionEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, noop.Outcome);
        Assert.Equal(imported.Export(), unchanged.Export());
        Assert.IsType<GraphMutationRejectedException>(staleAbsent);
        Assert.IsType<GraphMutationRejectedException>(staleRecreated);
        Assert.NotEqual(imported.Export(), recreated.Export());
        Assert.Equal(1, actual);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>An unrelated edge mutation invalidates an instance precondition before a no-op.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EnsureAsync_InstanceVersion_IsRecheckedBeforeNativeNoop(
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
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer.ReadVersionAsync(cancellationToken);
        await writer
            .Edge(Key("Beta", "Alpha"))
            .EnsureAsync(new EdgeInput<string>("Beta", "Alpha"), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .IfVersion(before)
            .Edge(Key())
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        var current = await writer.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.NotEqual(before.Export(), current.Export());
        Assert.Equal(
            2,
            await host
                .Set<VersionEdge>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Reads native node aliases and rejects old tokens across actual Host removal and readdition.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EnsureAsync_NodeVersion_PreservesNoopAndRejectsActualRemoveReaddAba(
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
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        await writer
            .Edge(Key())
            .RemoveAsync(cancellationToken);

        var before = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var imported = writer.ImportNodeVersion(before.Export());

        // Act
        var noop = await writer
            .Node("ALPHA")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken);

        var unchanged = await writer
            .Node("alpha")
            .ReadVersionAsync(cancellationToken);

        await writer
            .Node("Alpha")
            .IfVersion(imported)
            .RemoveUsingHostAsync(
                callbackCancellationToken =>
                    host.Database.ExecuteSqlRawAsync(
                        "DELETE FROM `VersionNodes` WHERE `Id` = 'Alpha'",
                        callbackCancellationToken),
                cancellationToken);

        var staleAbsent = await Record.ExceptionAsync(() => writer
            .Node("Alpha")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        await writer
            .Node("Alpha")
            .AddUsingHostAsync(
                callbackCancellationToken =>
                    host.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `VersionNodes` (`Id`) VALUES ('Alpha')",
                        callbackCancellationToken),
                cancellationToken);

        var after = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var staleReadded = await Record.ExceptionAsync(() => writer
            .Node("Alpha")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, noop.Outcome);
        Assert.Equal(before.Export(), unchanged.Export());
        Assert.IsType<GraphMutationRejectedException>(staleAbsent);
        Assert.IsType<GraphMutationRejectedException>(staleReadded);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            2,
            await host
                .Set<VersionNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
