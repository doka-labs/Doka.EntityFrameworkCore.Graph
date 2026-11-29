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

        string? directory = null;
        Exception? assertionFailure = null;

        // Act
        // WHY: Dispose the deliberately broken database owner inside the exception probe to capture and verify its
        // original cleanup diagnostics.
        // ReSharper disable once DisposeOnUsingVariable
        var failure = await Record.ExceptionAsync(async () => await database.DisposeAsync());

        // Assert
        try
        {
            var aggregate = Assert.IsType<AggregateException>(failure);
            directory = Assert.IsType<string>(aggregate.Data[NativeCleanupDiagnostics.DirectoryKey]);
            Assert.Equal(
                1008,
                Assert.IsType<MySqlException>(Assert.Single(aggregate.InnerExceptions))
                    .Number);

            Assert.Contains(directory, aggregate.Message, StringComparison.Ordinal);
            Assert.Equal(target, new DirectoryInfo(directory).Parent!.Parent!.Name);
            var stdout = await File.ReadAllTextAsync(
                Path.Combine(directory, "stdout.log"),
                TestContext.Current.CancellationToken);

            var stderr = await File.ReadAllTextAsync(
                Path.Combine(directory, "stderr.log"),
                TestContext.Current.CancellationToken);

            Assert.NotEmpty(stdout + stderr);
        }
        catch (Exception error)
        {
            assertionFailure = error;
        }

        // WHY: Defer assertion rethrow until the owned leaf is removed, preserving both failures if needed.
        if (directory is not null)
        {
            try
            {
                DeleteOwnedDiagnosticDirectory(directory);
            }
            catch (Exception cleanup) when (assertionFailure is not null)
            {
                throw new AggregateException(
                    "Diagnostic assertions and their owned artifact cleanup both failed.",
                    assertionFailure,
                    cleanup);
            }
        }

        if (assertionFailure is not null)
        {
            ExceptionDispatchInfo.Throw(assertionFailure);
        }

        Assert.False(Directory.Exists(directory));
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
