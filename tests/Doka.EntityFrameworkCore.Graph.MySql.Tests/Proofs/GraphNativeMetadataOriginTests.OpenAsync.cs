namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMetadataOriginTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects substituted engine authority before producing locking readers or later table proof.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_SuppressedCatalog_CannotCertifyAnActualTemporaryShadowOrAdmitEffects(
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

        using var catalog = PermanentCatalog(database.Name);
        using var engines = TransactionalCatalog();
        var substitution = new CatalogSubstitution(catalog, engines);
        await using var context = database.CreateContext(interceptor: substitution);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TABLE `MetadataHostState` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        // WHY: The controlled declaration creates the actual same-name shadow before the
        // Graph scope, without an ALTER, a transient namespace change or implicit Host commit.
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (702)", cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `MetadataHostState` (`Id`) VALUES (7)",
            cancellationToken);

        var actualTemporary = await ObserveTemporaryAsync(context, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is not mapped.");

        var nativeFacts = await scope.GetRuntimeFactsAsync(cancellationToken);
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var key = table.Property(nameof(NativeGraphInstance.Id));
        MySqlDataReader? actualLockReader = null;
        var observedKey = 0L;
        using var observation = database.Probe.Observe();

        // Act
        var rejection = await Record.ExceptionAsync(async () =>
        {
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                [key],
                new Dictionary<IProperty, object?> { [key] = 702L },
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            actualLockReader = read.Reader.DbDataReader as MySqlDataReader;

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                observedKey = read.Reader.DbDataReader.GetInt64(0);
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        });

        var effect = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (703)",
            null,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();

        // WHY: Close the formerly admitted control as well as the corrected rejection. The
        // expected failure below must describe false qualification, rather than fixture cleanup.
        await scope.CompensateAsync(
            rejection ?? new InvalidOperationException("Close substituted metadata proof."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var hostRows = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var hostRows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MetadataHostState` WHERE `Id` = 7",
            cancellationToken);

        var effectRows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 703",
            cancellationToken);

        var nativeActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
        await using var independent = database.CreateContext();
        await independent.Database.OpenConnectionAsync(cancellationToken);
        var committedHostRows = await ScalarAsync(
            independent,
            "SELECT COUNT(*) FROM `MetadataHostState` WHERE `Id` = 7",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(ExpectedTemporaryRows(nativeFacts), actualTemporary);

        // WHY: Runtime engine facts are native authority too. Their rejection must precede
        // the locking read rather than fabricate another reader merely to reach a later guard.
        Assert.Equal(0L, observedKey);
        Assert.Null(actualLockReader);
        Assert.Equal(0, substitution.TableSubstitutions);
        Assert.Equal(1, substitution.EngineSubstitutions);
        Assert.Null(substitution.TableReader);
        Assert.True(substitution.EngineReader?.IsClosed);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(rejection)
                .Reason);

        Assert.IsType<GraphMutationRejectedException>(effect);
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.False(boundary.MarkerCreated);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        Assert.Equal(1L, hostRows);
        Assert.Equal(0L, committedHostRows);
        Assert.Equal(0L, effectRows);
        Assert.True(nativeActive);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects genuine catalog rows redirected to another physical table by Host parameters.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_RedirectedNativeCatalogParameters_CannotCertifyAnotherActualTable(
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

        var redirect = new CatalogRedirect();
        await using var context = database.CreateContext(interceptor: redirect);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (702)", cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var actualTemporary = await ObserveTemporaryAsync(context, cancellationToken);
        var decoyName = await DecoyCatalogAsync(context, cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is not mapped.");

        var nativeFacts = await scope.GetRuntimeFactsAsync(cancellationToken);
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var key = table.Property(nameof(NativeGraphInstance.Id));
        MySqlDataReader? actualLockReader = null;
        var observedKey = 0L;
        using var observation = database.Probe.Observe();

        // Act
        var rejection = await Record.ExceptionAsync(async () =>
        {
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                [key],
                new Dictionary<IProperty, object?> { [key] = 702L },
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            actualLockReader = read.Reader.DbDataReader as MySqlDataReader;

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                observedKey = read.Reader.DbDataReader.GetInt64(0);
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        });

        var effect = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (703)",
            null,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        await scope.CompensateAsync(
            rejection ?? new InvalidOperationException("Close redirected metadata proof."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 703",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(ExpectedTemporaryRows(nativeFacts), actualTemporary);
        Assert.Equal("NativeNodes", decoyName);
        Assert.Equal(0L, observedKey);
        Assert.Null(actualLockReader);
        Assert.Equal(1, redirect.EngineRedirects);
        Assert.Equal(0, redirect.TableRedirects);

        // WHY: Final provider-bound parameter validation rejects the redirected engine request
        // before native dispatch. Neither its driver result nor a later table read may exist.
        Assert.Null(redirect.EngineReader);
        Assert.Null(redirect.TableReader);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(rejection)
                .Reason);

        Assert.IsType<GraphMutationRejectedException>(effect);
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.False(boundary.MarkerCreated);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        Assert.Equal(0L, remaining);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
