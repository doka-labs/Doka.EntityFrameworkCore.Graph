namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeRuntimeFactsOriginTests
{
    /// <summary>Decodes only the original native projection and preserves the returned reader's cleanup.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task OpenAsync_RuntimeFacts_RequireNativeOriginAndPreserveActualWrappedCleanup(
        string target,
        string reader,
        string mode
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

        using var synthetic = Synthetic(reader, database.Name);
        var callback = new Substitution(reader, mode, synthetic);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var completed = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (reader == "state")
            {
                await using var readScope = await MySqlGraphReadScope.OpenAsync(
                    binding,
                    execution,
                    true,
                    cancellationToken);

                callback.HealthSql = GraphNativeTransactionOracle.HealthSql(readScope.Lease);
                callback.Armed = true;
                var state = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(
                    readScope.Lease,
                    execution,
                    cancellationToken);

                completed = state.Active && state.Database == database.Name;
            }
            else
            {
                callback.Armed = reader == "runtime";
                await using var session = await MySqlGraphSession.OpenAsync(
                    binding,
                    execution,
                    true,
                    cancellationToken);

                if (reader == "engine")
                {
                    callback.Armed = true;
                    var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
                        ?? throw new InvalidOperationException("The actual instance table is not mapped.");

                    await session.RuntimeFacts.EnsureTransactionalAsync(session, [metadata], cancellationToken);
                }

                completed = session.RuntimeFacts.Database == database.Name;
            }
        });

        await using var native = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        native.Transaction = host.GetDbTransaction();
        native.CommandText = GraphNativeTransactionOracle.ActiveSql(native.Connection!);
        var active = Convert.ToInt64(await native.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        var sameHost = ReferenceEquals(host, context.Database.CurrentTransaction);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(sameHost);
        Assert.Equal(1L, active);
        Assert.Equal(0, database.Probe.OpenReaders);

        AssertOriginOutcome(mode, failure, completed, callback);
    }

    private static void AssertOriginOutcome(
        string mode,
        Exception? failure,
        bool completed,
        Substitution callback
    )
    {
        if (mode == "wrap")
        {
            Assert.Null(failure);
            Assert.True(completed);
            Assert.True(
                Assert.IsType<MySqlDataReader>(callback.NativeReader)
                    .IsClosed);

            var wrapper = Assert.IsType<Reader>(callback.Wrapper);
            Assert.True(wrapper.Disposed);
            Assert.Equal(0, wrapper.ReadCalls);
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.QualificationUndetermined,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.False(completed);

            if (mode == "suppress")
            {
                Assert.True(callback.SyntheticReader?.IsClosed);
            }
        }
    }
}
