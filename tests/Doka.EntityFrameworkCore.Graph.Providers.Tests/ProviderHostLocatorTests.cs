namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies set-based reads of full composite locators during coordinated Host persistence.</summary>
public sealed class ProviderHostLocatorTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostLocatorTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>A common graph key must stay in the predicate when the varying coordinate is folded.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_SharedPrefix_ReadsOnlyTheMatchingCompositeLocators(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var capture = new LocatorCapture();
        await using var host = database.CreateContext<PairTemporaryContext>(
            options => new PairTemporaryContext(
                new DbContextOptionsBuilder<PairTemporaryContext>(options).AddInterceptors(capture)
                    .Options,

                // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
                // ReSharper disable once AccessToDisposedClosure
                new PairProbe(database.Target, installed: false)),
            sharedConnection: native.Connection);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(new PairInstance { Id = 1 }, new PairInstance { Id = 2 });
        host.AddRange(
            new PairNode
            {
                Graph = 1,
                StorageId = 1,
                Key = "one",
            },
            new PairNode
            {
                Graph = 2,
                StorageId = 1,
                Key = "two",
            },
            new PairEdge
            {
                Graph = 2,
                Id = 1,
                From = "two",
                To = "two",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var writer = host
            .Graph<PairGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var saved = 0;
        var direct = 0L;
        var before = native.Capture();

        // Act
        await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    for (var index = 1; index <= 150; index++)
                    {
                        host.Add(
                            new PairEdge
                            {
                                Graph = 1,
                                Id = index,
                                From = "one",
                                To = "one",
                            });
                    }

                    saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    direct = await effects.DirectEdges!.LongCountAsync(callbackCancellationToken);
                },
                cancellationToken);

        var statements = native
            .Capture()
            .Since(before)
            .Statements;

        var stored = await host
            .Set<PairEdge>()
            .CountAsync(row => row.Graph == 1, cancellationToken);

        // Assert
        Assert.Equal(150, saved);
        Assert.Equal(150, stored);
        Assert.Equal(150L, direct);
        Assert.True(capture.SawSet);

        if (statements is not null)
        {
            // WHY: SQLite tracing sees direct ADO comparisons that the EF interceptor cannot observe.
            // One comparison command per edge would already reach the full input count.
            Assert.InRange(statements.Read, 1L, saved - 1L);
        }
    }

    /// <summary>One changed claim in a later comparison page rejects and rolls back the full group.</summary>
    [Theory]
    [MemberData(
        nameof(ProviderSqliteWriterTransactionTests.SqliteTargets),
        MemberType = typeof(ProviderSqliteWriterTransactionTests))]
    public async Task SaveGraphHostChangesAsync_TriggerChangesLaterClaim_RejectsTheWholeGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<PairTemporaryContext>(options =>

            // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            new PairTemporaryContext(options, new PairProbe(database.Target, installed: false)));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(
            new PairInstance { Id = 1 },
            new PairNode
            {
                Graph = 1,
                StorageId = 1,
                Key = "one",
            },
            new PairNode
            {
                Graph = 1,
                StorageId = 2,
                Key = "two",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER change_last_edge AFTER INSERT ON "PairEdges"
            WHEN NEW."Id" = 37
            BEGIN
                UPDATE "PairEdges" SET "To" = 'two' WHERE "Graph" = NEW."Graph" AND "Id" = NEW."Id";
            END
            """,
            cancellationToken);

        var writer = host
            .Graph<PairGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    for (var index = 1; index <= 40; index++)
                    {
                        // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                        // disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        host.Add(
                            new PairEdge
                            {
                                Graph = 1,
                                Id = index,
                                From = "one",
                                To = "one",
                            });
                    }

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed. The call captures the context twice: as receiver and as save delegate.
                    // ReSharper disable AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken);

                    // ReSharper restore AccessToDisposedClosure
                },
                (_, _) => Task.CompletedTask,
                cancellationToken));

        var stored = await host
            .Set<PairEdge>()
            .CountAsync(cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.Equal(0, stored);
    }

    /// <summary>Observes the provider translation of the varying physical key.</summary>
    private sealed class LocatorCapture : DbCommandInterceptor
    {
        internal bool SawSet { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            var sql = command.CommandText;
            SawSet |= sql.Contains("PairEdges", StringComparison.Ordinal)
                && (sql.Contains(" IN (", StringComparison.Ordinal) || sql.Contains("ANY (", StringComparison.Ordinal));

            return ValueTask.FromResult(result);
        }
    }
}
