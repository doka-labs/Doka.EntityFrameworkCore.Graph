namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>Confirms installed enforcement and preserves ordinary string bytes during qualification.</summary>
    [Theory]
    [MemberData(nameof(HostCheckModes))]
    public async Task Contains_Host_CheckModesPreserveStringContentsAndIdentifierKind(
        string target,
        string mode,
        string rejectedValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var identifier = mode.Contains("ANSI_QUOTES", StringComparison.Ordinal)
            ? "\"OwnerAddress0\""
            : "`OwnerAddress0`";

        var value = mode.Contains("NO_BACKSLASH_ESCAPES", StringComparison.Ordinal)
            ? rejectedValue
            : rejectedValue.Replace("\\", "\\\\", StringComparison.Ordinal);

        var sql = $$"""{{identifier}} <> '{{value.Replace("'", "''", StringComparison.Ordinal)}}'""";
        var mariaDb = MariaDbTarget
            .Selected()
            .Single(item => item.Alias == target)
            .IsMariaDb;

        var installed = mariaDb
            ? sql
            : $$"""
            {{identifier}} <> '{{rejectedValue
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("'", "''", StringComparison.Ordinal)}}'
            """;

        var installationMode = mariaDb
            ? mode
            : string.Join(
                ',',
                mode
                    .Split(',')
                    .Where(part =>
                        part is not "NO_BACKSLASH_ESCAPES"));

        // WHY: MySQL bugs #111892 and #112179 reparse CHECK DDL with different escaping rules.
        // Install equivalent Host semantics under the DDL-safe mode, then qualify under the requested mode.
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(
                target,
                "check",
                sql,
                installed,
                mode,
                rejectedValue,
                installationMode),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }
}
