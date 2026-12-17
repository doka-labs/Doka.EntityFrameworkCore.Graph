namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies real native cleanup failures retain evidence before shared container teardown.</summary>
public sealed class GraphFixtureCleanupDiagnosticsTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly-owned server and independently claimed test databases.</summary>
    public GraphFixtureCleanupDiagnosticsTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Accepts only the trigger backup of MariaDB 12.3.4, never another file or version.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(GraphJournalTests.MariaDbTargets), MemberType = typeof(GraphJournalTests))]
    public async Task DisposeAsync_LeftoverFile_AcceptsOnlyTheKnownTriggerBackup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var backup = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var other = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await CreateFileAsync(backup, "edge.TRG-", cancellationToken);
        await CreateFileAsync(other, "edge.unknown", cancellationToken);
        var affected = backup.Target.ServerVersion == new Version(12, 3, 4);

        // Act
        // WHY: The owners are disposed inside the probe to observe their cleanup result.
        // ReSharper disable once DisposeOnUsingVariable
        var backupFailure = await Record.ExceptionAsync(async () => await backup.DisposeAsync());

        // ReSharper disable once DisposeOnUsingVariable
        var otherFailure = await Record.ExceptionAsync(async () => await other.DisposeAsync());

        foreach (var failure in new[] { backupFailure, otherFailure })
        {
            if (failure?.Data[NativeCleanupDiagnostics.DirectoryKey] is string directory)
            {
                DeleteOwnedDiagnosticDirectory(directory);
            }
        }

        // Assert
        Assert.Equal(affected, backupFailure is null);
        Assert.Equal(
            MySqlErrorCode.DatabaseDropRemoveDir,
            Assert.IsType<MySqlException>(
                    Assert.Single(
                        Assert.IsType<AggregateException>(otherFailure)
                            .InnerExceptions))
                .ErrorCode);
    }

    private static async Task CreateFileAsync(
        NativeDatabase database,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $"SELECT 1 INTO OUTFILE '/var/lib/mysql/{database.Name}/{name}'";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Preserves real server logs and the actual DROP failure without retrying or hiding it.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_DatabaseCleanupFailure_RetainsContainerLogsBeforeServerTeardown(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Removing only this test's uniquely owned database triggers the real cleanup failure branch.
        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = $$"""
                DROP DATABASE {{context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(database.Name)}}
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // Act
        // WHY: Dispose the deliberately broken database owner inside the exception probe to capture and verify its
        // original cleanup diagnostics.
        // ReSharper disable once DisposeOnUsingVariable
        var failure = await Record.ExceptionAsync(async () => await database.DisposeAsync());
        var directory = failure?.Data[NativeCleanupDiagnostics.DirectoryKey] as string;
        var retainedLogs = string.Empty;
        Exception? logReadFailure = null;
        Exception? cleanupFailure = null;

        // WHY: Read the retained evidence and remove the owned leaf before any assertion can fail, so a failed
        // assertion never leaves diagnostic artifacts behind.
        if (directory is not null)
        {
            logReadFailure = await Record.ExceptionAsync(async () => retainedLogs =
                await File.ReadAllTextAsync(Path.Combine(directory, "stdout.log"), cancellationToken)
                + await File.ReadAllTextAsync(Path.Combine(directory, "stderr.log"), cancellationToken));

            cleanupFailure = Record.Exception(() => DeleteOwnedDiagnosticDirectory(directory));
        }

        var directoryRemains = Directory.Exists(directory);

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.NotNull(directory);
        Assert.Equal(directory, Assert.IsType<string>(aggregate.Data[NativeCleanupDiagnostics.DirectoryKey]));
        Assert.Equal(
            1008,
            Assert.IsType<MySqlException>(Assert.Single(aggregate.InnerExceptions))
                .Number);

        Assert.Contains(directory, aggregate.Message, StringComparison.Ordinal);
        Assert.Equal(target, new DirectoryInfo(directory).Parent!.Parent!.Name);
        Assert.Null(logReadFailure);
        Assert.NotEmpty(retainedLogs);
        Assert.Null(cleanupFailure);
        Assert.False(directoryRemains);
    }

    /// <summary>Removes empty container parents while retaining unrelated failure evidence and the profile.</summary>
    /// <param name="retainSibling">Whether another failure owns a leaf in the same container directory.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteOwnedDiagnosticDirectory_DiagnosticCleanup_PreservesTheProfileAndAnySiblingEvidence(
        bool retainSibling
    )
    {
        // Arrange
        var root = Path.Combine(
            Path.GetTempPath(),
            "graph-diagnostic-cleanup-"
            + Guid
                .NewGuid()
                .ToString("N"));

        var profile = Path.Combine(root, "profile");
        var container = Path.Combine(profile, "container");
        var leaf = Path.Combine(
            container,
            Guid
                .NewGuid()
                .ToString("N"));

        var sibling = Path.Combine(container, "another-failure");
        Directory.CreateDirectory(leaf);
        File.WriteAllText(Path.Combine(leaf, "stdout.log"), "owned evidence");

        if (retainSibling)
        {
            Directory.CreateDirectory(sibling);
            File.WriteAllText(Path.Combine(sibling, "stderr.log"), "other evidence");
        }

        try
        {
            // Act
            DeleteOwnedDiagnosticDirectory(leaf);

            // Assert
            Assert.False(Directory.Exists(leaf));
            Assert.True(Directory.Exists(profile));
            Assert.Equal(retainSibling, Directory.Exists(container));

            if (retainSibling)
            {
                Assert.Equal("other evidence", File.ReadAllText(Path.Combine(sibling, "stderr.log")));
            }
        }
        finally
        {
            // WHY: This synthetic filesystem control owns its complete unique temporary root.
            Directory.Delete(root, recursive: true);
        }
    }

    private static void DeleteOwnedDiagnosticDirectory(
        string directory
    )
    {
        var container = Directory.GetParent(directory)
            ?? throw new InvalidOperationException("The diagnostic leaf has no container directory.");

        // WHY: Only the unique leaf is recursively owned. A sibling failure can appear before parent deletion.
        Directory.Delete(directory, recursive: true);

        try
        {
            Directory.Delete(container.FullName, recursive: false);
        }
        catch (DirectoryNotFoundException)
        {
            // WHY: Another completed cleanup may have removed the same empty container parent first.
        }
        catch (IOException) when (HasSiblingEvidenceOrWasRemoved(container.FullName))
        {
            // WHY: A nonempty parent belongs to another failure; leave its evidence and profile untouched.
        }
    }

    private static bool HasSiblingEvidenceOrWasRemoved(
        string directory
    )
    {
        try
        {
            return Directory
                .EnumerateFileSystemEntries(directory)
                .Any();
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
    }
}
