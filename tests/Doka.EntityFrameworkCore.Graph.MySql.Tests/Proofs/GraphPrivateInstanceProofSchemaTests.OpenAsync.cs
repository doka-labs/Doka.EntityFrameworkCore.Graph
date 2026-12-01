using MySqlGuidFormat = Doka.EntityFrameworkCore.MySql.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    [Theory]
    [MemberData(nameof(WorksetCases))]
    public async Task OpenAsync_ActualChar36OperationalTransport_ExecutesTemporaryAndInstalledWorksets(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider => provider
                .DefaultGuidFormat(MySqlGuidFormat.Char36)
                .UseGraphs());

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("NeutralWork"));
                }
            },
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(new NativeGraphInstance { Id = 7 });
        context.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        // Act
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        await using var workset = installed
            ? await MySqlGraphInstalledWorkset<long>.CreateAsync(session, GraphInstanceKey.Of(7L), cancellationToken)
            : await MySqlGraphTemporaryWorkset<long>.CreateAsync(session, GraphInstanceKey.Of(7L), cancellationToken);

        await workset.SeedAsync(1, cancellationToken);
        var first = await GraphTemporaryWorksetTests.DrainAsync(workset, 2, cancellationToken);
        var added = await workset.AddNextBatchAsync(new long[] { 2, 2 }, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);
        var second = await GraphTemporaryWorksetTests.DrainAsync(workset, 2, cancellationToken);

        // WHY: The Act phase deliberately closes workset and session before Assert.Equal(new long[] { 1 }, first);
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        // WHY: Act closes the session before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.Equal(new long[] { 1 }, first);
        Assert.Equal(1, added);
        Assert.True(advanced);
        Assert.Equal(new long[] { 2 }, second);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
