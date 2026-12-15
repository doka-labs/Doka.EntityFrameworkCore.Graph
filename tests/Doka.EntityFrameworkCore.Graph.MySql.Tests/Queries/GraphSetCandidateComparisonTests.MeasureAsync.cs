namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task MeasureAsync_NativeSetReferenceAndCandidates_ReportCompleteOperationCosts(
        string target,
        string shape,
        bool candidate,
        bool indexed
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

        await using var host = database.CreateContext();
        AddFixtureRows(host, shape);
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var options = OptionsFor(candidate, indexed);

        var scope = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(options);

        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 12)
            .Where(pair => pair.Target.Key >= 14);

        var origins = scope
            .Host(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7))
            .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key)
            .OrderBy(row => row.Id)
            .Select(row => row.Id);

        var privatePage = scope
            .Nodes
            .Where(node => node.Key != 3 && node.Key != 6 && node.Key != 9 && node.Key != 12 && node.Key != 15)
            .Select(node => node.Key);

        var hostPage = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => row.Id)
            .Where(key => key != 3 && key != 6 && key != 9 && key != 12 && key != 15);

        List<NativeOperationMeasurement> measurements = [];
        using var observation = database.Probe.Observe();

        // Act
        var first = await NativeOperationComparison.MeasureAsync(
            "V16-cold",
            host,
            database,
            measurements,
            origins.ToListAsync,
            operationCancellationToken: cancellationToken);

        var warm = await NativeOperationComparison.MeasureAsync(
            "V16-warm",
            host,
            database,
            measurements,
            origins.ToListAsync,
            operationCancellationToken: cancellationToken);

        var owned = await NativeOperationComparison.MeasureAsync(
            "V17-private-projection",
            host,
            database,
            measurements,
            operationCancellationToken => privatePage.ToPageAsync(
                new GraphPageRequest.Offset(0, 4, true),
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var composed = await NativeOperationComparison.MeasureAsync(
            "V17-Host-composition",
            host,
            database,
            measurements,
            operationCancellationToken => hostPage.ToPageAsync(
                new GraphPageRequest.Offset(0, 4, true),
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var next = await NativeOperationComparison.MeasureAsync(
            "V17-private-forward-seek",
            host,
            database,
            measurements,
            operationCancellationToken => privatePage.ToPageAsync(
                new GraphPageRequest.Seek(owned.After, SeekDirection.Forward, 4, true),
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var previous = await NativeOperationComparison.MeasureAsync(
            "V17-private-backward-seek",
            host,
            database,
            measurements,
            operationCancellationToken => privatePage.ToPageAsync(
                new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 4, true),
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var empty = await NativeOperationComparison.MeasureAsync(
            "V17-private-empty",
            host,
            database,
            measurements,
            operationCancellationToken => privatePage.ToPageAsync(
                new GraphPageRequest.Offset(1000, 4, true),
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var firstOwners = await ReadListAsync(origins, cancellationToken);
        var privateOwners = await ReadPageAsync(privatePage, candidate, cancellationToken);
        var hostOwners = await ReadPageAsync(hostPage, candidate, cancellationToken);
        _output.WriteLine(
            "SET_CANDIDATE_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Shape = shape,
                    Candidate = candidate,
                    Indexed = indexed,
                    Nodes = 16,
                    Edges = shape == "cycle"
                        ? 16
                        : 36,
                    Origins = 12,
                    SelectedTargets = 3,
                    First = first,
                    Warm = warm,
                    PrivateBasis = owned.Items,
                    HostBasis = composed.Items,
                    NativeOwnerFootprints = new
                    {
                        Existential = firstOwners,
                        PrivateBasis = privateOwners,
                        HostBasis = hostOwners,
                    },
                    Measurements = measurements,
                    Limit =
                        "Diagnostic only. Native session counters include the ending status observation. EF command "
                        + "counts omit direct ADO workspace commands, which native Com_* and traffic counters "
                        + "still observe. "
                        + "Logical peak includes every charged search/helper/DB copy; "
                        + "owner samples use the same native "
                        + "execution paths in separate controlled calls. Structural and native counters above "
                        + "use the actual "
                        + "public terminals including position binding. "
                        + "Logical records are not measured native bytes or "
                        + "total process peak RAM. No thresholds.",
                }));

        // Assert
        Assert.Equal(
            Enumerable
                .Range(1, 12)
                .Select(value => (long)value),
            first);

        Assert.Equal(first, warm);
        Assert.Equal(first, firstOwners.Values);
        Assert.Equal(new long[] { 1, 2, 4, 5 }, owned.Items);
        Assert.Equal(owned.Items, privateOwners.Values);
        Assert.Equal(new long[] { 1, 2, 4, 5 }, composed.Items);
        Assert.Equal(composed.Items, hostOwners.Values);
        Assert.Equal(owned.Items, previous.Items);
        Assert.Equal(new long[] { 7, 8, 10, 11 }, next.Items);
        Assert.Empty(empty.Items);
        Assert.Equal(11L, empty.TotalCount);
        Assert.Equal(11L, next.TotalCount);
        Assert.Equal(11L, owned.TotalCount);
        Assert.Equal(11L, composed.TotalCount);
        Assert.Equal(candidate, privateOwners.NativeBasisQualified);
        Assert.Equal(candidate, hostOwners.NativeBasisQualified);
        Assert.Equal(indexed, privateOwners.NativeOrderIndexQualified);
        Assert.Equal(indexed, hostOwners.NativeOrderIndexQualified);
        Assert.Equal(0, firstOwners.RetainedAfterCleanup);
        Assert.Equal(0, privateOwners.RetainedAfterCleanup);
        Assert.Equal(0, hostOwners.RetainedAfterCleanup);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static GraphQueryOptions OptionsFor(
        bool candidate,
        bool indexed
    )
    {
        return new GraphQueryOptions
        {
            MaxRetainedSearchStates = 1_000_000,
            MaxExaminedTransitions = 1_000_000,
            Algorithms = new GraphAlgorithmOptions
            {
                ExistentialStrategy = candidate
                    ? GraphExistentialStrategy.CommonReverse
                    : GraphExistentialStrategy.PairRelation,
                ResultBasisStrategy = indexed switch
                {
                    true => GraphResultBasisStrategy.SharedIndexed,
                    _ when candidate => GraphResultBasisStrategy.Shared,
                    _ => GraphResultBasisStrategy.Direct,
                },
            },
        };
    }

    private static void AddFixtureRows(
        NativeContext host,
        string shape
    )
    {
        host.Add(new NativeGraphInstance { Id = 7 });

        for (var key = 1; key <= 16; key++)
        {
            host.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = key,
                    Enabled = true,
                    Payload = "payload-" + key,
                });
        }

        if (shape == "cycle")
        {
            for (var key = 1; key <= 16; key++)
            {
                host.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = key,
                        ToId = key == 16
                            ? 1
                            : key + 1,
                        Enabled = true,
                    });
            }
        }
        else
        {
            for (var key = 1; key <= 12; key++)
            {
                for (var destination = 14; destination <= 16; destination++)
                {
                    host.Add(
                        new NativeEdge
                        {
                            GraphId = 7,
                            FromId = key,
                            ToId = destination,
                            Enabled = true,
                        });
                }
            }
        }
    }
}
