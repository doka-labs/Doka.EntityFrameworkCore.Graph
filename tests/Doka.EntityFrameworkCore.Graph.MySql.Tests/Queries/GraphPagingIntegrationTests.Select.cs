namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Select_Import_RejectsMissingExtraAndWrongTypedComponentsBeforeNativeIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);
        var original = page.After!.Export();
        var missing = JsonNode.Parse(original)!.AsArray();
        missing[3]!
            .AsArray()
            .RemoveAt(0);

        var extra = JsonNode.Parse(original)!.AsArray();
        extra[3]!
            .AsArray()
            .Add(new JsonArray("i64", "9"));

        var wrongType = JsonNode.Parse(original)!.AsArray();
        wrongType[3]!
            .AsArray()[0] = new JsonArray("string", "wrong");

        byte[][] malformed =
        [
            Encoding.UTF8.GetBytes(missing.ToJsonString()),
            Encoding.UTF8.GetBytes(extra.ToJsonString()), Encoding.UTF8.GetBytes(wrongType.ToJsonString()),
        ];

        using var observation = database.Probe.Observe();

        // Act
        var failures = malformed
            .Select(bytes => Record.Exception(() => query.ImportPosition(bytes)))
            .ToArray();

        var foreignPosition = await Record.ExceptionAsync(() => query
            .Where(key => key > 1)
            .ToPageAsync(
                new GraphPageRequest.Seek(page.After, SeekDirection.Forward, 2),
                cancellationToken));

        // Assert
        Assert.All(
            failures.Append(foreignPosition),
            failure =>
            {
                var position = Assert.IsType<GraphQueryException>(failure);
                Assert.Equal(GraphQueryFailureReason.InvalidPosition, position.Reason);
                Assert.Equal(GraphErrorCode.InvalidPosition, position.Code);
            });

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
