namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains the unchanged mutation primary and ordinary observation aggregation separately.</summary>
    [Theory]
    [MemberData(nameof(RuntimeReaderCases))]
    public async Task EnsureTransactionalAsync_RuntimeAndEngineReaders_UseTheActualCallerCleanupAuthority(
        string target,
        string stage,
        bool mutation,
        bool cancel
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await CreateDatabaseAsync(target, cleanupCancellationToken);
        var managedReadFailure = new InvalidOperationException("A managed wrapper cannot supply runtime facts.");
        var cleanupFailure = new IOException("Injected independent runtime-facts reader disposal failure.");
        var prefix = stage is "facts"
            ? "SELECT VERSION(), DATABASE(), @@innodb_page_size"
            : "SELECT requested.Ordinal, actual.ENGINE";

        var fault = new CatalogReaderFault(
            managedReadFailure,
            cleanupFailure,
            prefix,
            cancelAfterNativeRead: cancel
                ? provided
                : null);

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cleanupCancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        MySqlGraphMutationScope? scope = null;
        MySqlGraphSession? session = null;
        var boundary = new MySqlGraphMutationBoundary();
        MySqlGraphRuntimeFacts? runtime = null;

        if (mutation)
        {
            scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

            if (stage is "engine")
            {
                runtime = await MySqlGraphRuntimeFacts.ReadAsync(scope.Lease, execution, cancellationToken);
            }
        }
        else
        {
            session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);

            if (stage is "engine")
            {
                runtime = await MySqlGraphRuntimeFacts.ReadAsync(session, cancellationToken);
            }
        }

        var entity = context.Model.FindEntityType(typeof(Owner))
            ?? throw new InvalidOperationException("The actual runtime qualification owner is absent.");

        fault.Armed = true;

        // Act
        var observed = await Record.ExceptionAsync(async () =>
        {
            if (scope is { } frame)
            {
                if (runtime is { } facts)
                {
                    await facts.EnsureTransactionalAsync(frame.Lease, execution, [entity], cancellationToken);
                }
                else
                {
                    await MySqlGraphRuntimeFacts.ReadAsync(frame.Lease, execution, cancellationToken);
                }
            }
            else if (session is { } observation)
            {
                if (runtime is { } facts)
                {
                    await facts.EnsureTransactionalAsync(observation, [entity], cancellationToken);
                }
                else
                {
                    await MySqlGraphRuntimeFacts.ReadAsync(observation, cancellationToken);
                }
            }
            else
            {
                throw new InvalidOperationException("The native parser has no actual execution owner.");
            }
        });

        fault.Armed = false;
        var recorded = boundary.CleanupFailures.ToArray();

        if (scope is not null)
        {
            await scope.CompensateAsync(
                observed ?? new InvalidOperationException("Expected parser failure."),
                cleanupCancellationToken);

            await scope.DisposeAsync();
        }

        if (session is not null)
        {
            await session.DisposeAsync();
        }

        await using var probe = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        probe.Transaction = host.GetDbTransaction();
        probe.CommandText = "SELECT 1";
        var native = await probe.ExecuteScalarAsync(cleanupCancellationToken);

        // Assert
        Assert.True(fault.Reader is { InnerDisposed: true, ManagedReadCalls: 0 });
        Assert.NotSame(managedReadFailure, observed);
        Assert.Equal(cancel, provided.IsCancellationRequested);
        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));

        if (mutation)
        {
            Assert.Same(observed, boundary.PrimaryFailure);

            if (cancel)
            {
                Assert.Equal(
                    cancellationToken,
                    Assert.IsType<OperationCanceledException>(observed, exactMatch: false)
                        .CancellationToken);

                Assert.Same(cleanupFailure, Assert.Single(recorded));
                Assert.Same(cleanupFailure, Assert.Single(boundary.CleanupFailures));
            }
            else
            {
                Assert.Same(cleanupFailure, observed);
                Assert.Empty(recorded);
                Assert.Empty(boundary.CleanupFailures);
            }
        }
        else
        {
            if (cancel)
            {
                var causes = Assert.IsType<AggregateException>(observed)
                    .InnerExceptions;

                Assert.Equal(2, causes.Count);
                Assert.Equal(
                    cancellationToken,
                    Assert.IsType<OperationCanceledException>(causes[0], exactMatch: false)
                        .CancellationToken);

                Assert.Same(cleanupFailure, causes[1]);
            }
            else
            {
                Assert.Same(cleanupFailure, observed);
            }

            Assert.Null(boundary.PrimaryFailure);
            Assert.Empty(recorded);
            Assert.Empty(boundary.CleanupFailures);
        }

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
