namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Records the actual native record that blocks a foreign-scope indexed update.</summary>
    [Theory]
    [MemberData(nameof(AuxiliaryLockPaths))]
    public async Task InspectAsync_AuxiliaryScopeDiagnosticRecordsActualForeign_WaitIndex(
        string target,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 10",
            cancellationToken);

        await using var observer = GraphWriteReadBasisTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var kind = path is "parent-scope" or "parent-page" or "parent-suffix"
            ? GraphSourceKind.Edge
            : GraphSourceKind.Window;

        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind == kind);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiterId = ((MySqlConnection)competitor.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        using var observation = database.Probe.Observe();
        MySqlGraphWriteProtection.MaintenanceScope? maintenance = null;
        MySqlGraphPhysicalSource.Range? range = null;
        Task<int>? pending = null;
        WriterLockWaitObservation? wait = null;
        var completedBeforeRelease = false;
        var affected = 0;
        Exception? failure = null;

        // Act
        try
        {
            if (path is "maintenance")
            {
                maintenance = await MySqlGraphWriteProtection.InspectAsync(
                    frame,
                    binding,
                    "ALPHA",
                    MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
                    null,
                    cancellationToken);
            }
            else
            {
                var values = AuxiliaryScopeValues(source, path);
                range = await MySqlGraphPhysicalSource.AcquireAsync(frame, source.Metadata, values, cancellationToken);

                if (path is "parent-page" or "parent-suffix")
                {
                    using var cursor = range.OpenCursor(source.Metadata.FindPrimaryKey()!.Properties);

                    using (var first = await cursor.ReadAsync(1, cancellationToken))
                    {
                        Assert.NotNull(first);
                        Assert.Equal(1, first.Count);
                        Assert.Equal(10L, first.Value(0, source.Metadata.FindProperty(nameof(SourceControlEdge.Id))!));
                    }

                    if (path is "parent-page")
                    {
                        using var last = await cursor.ReadAsync(1, cancellationToken);
                        Assert.Null(last);
                    }
                    else
                    {
                        using var processing = frame.BeginNativeScalarObservation(cancellationToken);
                        var last = await MySqlGraphCommand.ReadProtectionAsync(
                            frame.Lease,
                            execution,
                            """
                            SELECT 1
                            FROM `SourceControlEdges` FORCE INDEX (`PRIMARY`)
                            WHERE `Tenant` = 'ALPHA' AND `Id` > 10
                            ORDER BY `Tenant`, `Id` LIMIT 1 FOR UPDATE
                            """,
                            [],
                            cancellationToken);

                        Exception? lastFailure = null;

                        try
                        {
                            var native = last.NativeReader
                                ?? throw new InvalidOperationException("The diagnostic has no native reader.");

                            Assert.False(await native.ReadAsync(cancellationToken));
                            Assert.False(await native.NextResultAsync(cancellationToken));
                        }
                        catch (Exception primary)
                        {
                            lastFailure = primary;
                        }

                        lastFailure = await MySqlGraphMutationCleanup.DisposeAsync(boundary, last.Reader, lastFailure);

                        GraphReadCleanup.Throw(lastFailure);
                        frame.Validate(cancellationToken);
                    }
                }
            }

            WriteHeldCommands(database, path);

            pending = competitor.Database.ExecuteSqlRawAsync(
                """
                UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
                WHERE `Tenant` = 'BETA' AND `StorageId` = 22
                """,
                watchdog.Token);

            while (!pending.IsCompleted)
            {
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(observer, waiterId, holderId, watchdog.Token);

                if (wait is not null)
                {
                    break;
                }
            }

            completedBeforeRelease = pending.IsCompleted;
            _output.WriteLine("Native " + path + " wait: " + JsonSerializer.Serialize(wait));
        }
        catch (Exception primary)
        {
            failure = primary;
        }
        finally
        {
            failure = GraphReadCleanup.Capture(maintenance, failure);
            failure = GraphReadCleanup.Capture(range, failure);

            try
            {
                await frame.CompensateAsync(
                    failure ?? new IOException("Release the diagnostic holder."),
                    CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            failure = await GraphReadCleanup.CaptureAsync(frame, failure);

            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            if (pending is not null)
            {
                try
                {
                    affected = await pending;
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }
        }

        GraphReadCleanup.Throw(failure);

        // Assert
        Assert.Equal(wait is null, completedBeforeRelease);

        if (wait is not null)
        {
            Assert.Equal(holderId, wait.BlockingThreadId);
            Assert.Equal(waiterId, wait.WaitingThreadId);
            Assert.Equal("LOCK WAIT", wait.WaitingState);
            Assert.Contains("SourceControl", wait.Blocking.Table, StringComparison.Ordinal);
        }

        Assert.Equal(1, affected);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, observer.NativeOpenReaders);
    }

    /// <summary>Even a SELECT-only interceptor rewrite cannot substitute for a qualified protection producer.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task InspectAsync_Exclusive_DrainRejectsARewrittenProjectionBeforeNativeDispatch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var projection = new DrainProjection(
            rewrite: true,
            indexHint: database.Target.IsMariaDb
                ? "FORCE INDEX"
                : "USE INDEX");

        await using var context = database.CreateContext(interceptor: projection);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var table = new MySqlGraphMutationTable(node.Metadata, context.GetService<ISqlGenerationHelper>());
        projection.WideColumns = string.Join(", ", table.Properties.Select(property => table.Column(property)));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var acquisition = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
        });

        var retained = execution.RetainedRecords;
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native projection rewrite was not rejected."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(projection.Rewritten);
        Assert.Equal(0, projection.FieldCount);
        Assert.Equal(0, projection.RowsRead);
        Assert.Equal(0L, retained);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private void WriteHeldCommands(
        NativeDatabase database,
        string path
    )
    {
        foreach (var command in database.Probe.Commands.Where(command
            => command.Sql.Contains("SourceControl", StringComparison.Ordinal)
            && command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)))
        {
            _output.WriteLine("Held " + path + ": " + command.Sql);
            _output.WriteLine(
                "Native arguments: "
                + JsonSerializer.Serialize(
                    command.Parameters.Select(parameter => new
                    {
                        parameter.Name,
                        parameter.Value,
                    })));
        }
    }

    private static Dictionary<IProperty, object?> AuxiliaryScopeValues(
        GraphSourceDescriptor source,
        string path
    )
    {
        var values = new Dictionary<IProperty, object?>
        {
            [source.Metadata.FindProperty("Tenant")!] = "ALPHA",
        };

        if (path is "owner-point")
        {
            values.Add(source.Metadata.FindProperty(nameof(SourceControlWindow.Edge))!, 10L);
        }

        return values;
    }
}
