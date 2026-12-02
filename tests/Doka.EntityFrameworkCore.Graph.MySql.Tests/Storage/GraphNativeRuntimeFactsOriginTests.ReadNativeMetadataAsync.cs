namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeRuntimeFactsOriginTests
{
    /// <summary>Uses the actual converted native catalog parameter without reevaluating its converter.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadNativeMetadataAsync_CatalogStringParameterConversion_OccursOnceBeforeNativeExecution(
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

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var readScope = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        var original = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native text mapping is absent.");

        var counter = new ConversionCounter();
        var converter = new ValueConverter<string, string>(value => counter.Convert(value), value => value);
        var mapping = original.WithComposedConverter(converter) as RelationalTypeMapping
            ?? throw new InvalidOperationException("The composed native text mapping is absent.");

        // Act
        var dispatched = await MySqlGraphCommand.ReadNativeMetadataAsync(
            readScope.Lease,
            execution,
            CatalogSql,
            [new MySqlGraphParameter("catalogTable", mapping, "source-table", false)],
            cancellationToken);

        await using var returned = dispatched.Reader;
        var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
        var found = await native.ReadAsync(cancellationToken);
        var actual = found
            ? native.GetString(0)
            : null;

        var extra = await native.ReadAsync(cancellationToken);

        // WHY: The Act phase deliberately closes returned before Assert.Equal(1, counter.Calls); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await returned.DisposeAsync();

        // Assert
        Assert.Equal(1, counter.Calls);
        Assert.True(found);
        Assert.Equal("NativeGraphs", actual);
        Assert.False(extra);
        Assert.True(native.IsClosed);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects observable final native parameter changes before catalog result transfer.</summary>
    [Theory]
    [MemberData(nameof(ParameterProfiles))]
    public async Task ReadNativeMetadataAsync_FinalCatalogParameterFacet_ChangesCannotReachNativeExecution(
        string target,
        string stage,
        string facet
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

        var mutation = new ParameterMutation(stage, facet);
        await using var context = database.CreateContext(interceptor: mutation);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var readScope = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        var mapping = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native text mapping is absent.");

        var transferred = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            var dispatched = await MySqlGraphCommand.ReadNativeMetadataAsync(
                readScope.Lease,
                execution,
                CatalogSql,
                [new MySqlGraphParameter("catalogTable", mapping, "NativeGraphs", false)],
                cancellationToken);

            await using var unexpected = dispatched.Reader;
            transferred = true;
        });

        // WHY: The Act phase deliberately closes readScope before await using var native = context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await readScope.DisposeAsync();
        await using var native = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        native.Transaction = host.GetDbTransaction();
        native.CommandText = GraphNativeTransactionOracle.ActiveSql(native.Connection!);
        var active = Convert.ToInt64(await native.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        // Assert
        Assert.Equal(1, mutation.Calls);
        Assert.True(mutation.NativeCommand);
        Assert.NotNull(mutation.Before);
        Assert.NotNull(mutation.After);
        Assert.NotEqual(mutation.Before, mutation.After);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(transferred);
        Assert.Equal(0, mutation.Executed);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(1L, active);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
