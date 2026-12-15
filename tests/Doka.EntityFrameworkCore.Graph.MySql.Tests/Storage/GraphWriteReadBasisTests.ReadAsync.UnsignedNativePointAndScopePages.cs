namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(UnsignedRoots))]
    public async Task ReadAsync_UnsignedNativePointAndScopePages_PreserveTheUpperDomainAndParameterSignedness(
        string target,
        string profile,
        bool point
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        var name = profile is "uint"
            ? nameof(CurrentRow.UIntId)
            : nameof(CurrentRow.ULongId);

        var property = source.Metadata.FindProperty(name)!;
        var first = profile is "uint"
            ? (object)(uint.MaxValue - 6)
            : ulong.MaxValue - 6;

        var physical = source.Metadata.FindPrimaryKey()!.Properties;
        var values = new[] { 1L, 7L, first };
        using var root = point
            ? MySqlGraphWriterSourceQuery.BindAddress(
                frame,
                source,
                GraphInstanceKey.Of(s_scope),
                physical,
                values,
                MySqlGraphWriterLock.Share)
            : MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(s_scope),
                MySqlGraphWriterLock.Share);

        List<object?> locators = [];
        List<Guid> ids = [];
        using var observation = database.Probe.Observe();

        // Act
        while (true)
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);

            if (rows is null)
            {
                break;
            }

            locators.Add(root.Value(rows[0], property));
            ids.Add((Guid)root.Value(rows[0], source.Metadata.FindProperty(nameof(CurrentRow.PublicId))!)!);
        }

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal( and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            point
                ? new[] { IdFor(1) }
                : [IdFor(1), IdFor(2)],
            ids);

        Assert.Equal(first, locators[0]);
        Assert.All(
            locators,
            value => Assert.True(
                profile is "uint"
                    ? Assert.IsType<uint>(value) > int.MaxValue
                    : Assert.IsType<ulong>(value) > long.MaxValue));

        var native = database
            .Probe
            .Commands
            .SelectMany(command => command.Parameters)
            .Where(parameter => parameter.Value is uint or ulong)
            .ToArray();

        Assert.NotEmpty(native);
        Assert.All(
            native,
            parameter => Assert.Equal(
                profile is "uint"
                    ? DbType.UInt32
                    : DbType.UInt64,
                parameter.DbType));

        Assert.Equal(
            profile is "uint"
                ? "int unsigned"
                : "bigint unsigned",
            property.GetRelationalTypeMapping()
                .StoreTypeNameBase);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(ParticipationChanges))]
    public async Task ReadAsync_CurrentRoots_ExcludeExternalParticipationChangesAndDeletionFromAnActualOldView(
        string target,
        string profile,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await OpenProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = Source(host);
        var before = await OrdinaryPayload(host, source, IdFor(1))
            .ToListAsync(cancellationToken);

        await using var writer = database.CreateContext();
        var selected = Query(writer, profile)
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101);

        var affected = change switch
        {
            "disabled" => await selected.ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Enabled, false),
                cancellationToken),
            "deleted" => await selected.ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Deleted, true),
                cancellationToken),
            _ => await selected.ExecuteDeleteAsync(cancellationToken),
        };

        await using var independent = database.CreateContext();
        var fresh = await OrdinaryPayload(independent, Source(independent), IdFor(1))
            .ToListAsync(cancellationToken);

        var old = await OrdinaryPayload(host, source, IdFor(1))
            .ToListAsync(cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, source, IdFor(1));
        using var observation = database.Probe.Observe();

        // Act
        using var current = await root.ReadAsync(execution, 1, cancellationToken);

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(s_expectedStringBefore, before); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(s_expectedStringBefore, before);
        Assert.Equal(s_expectedStringBefore, old);
        Assert.Equal(1, affected);
        Assert.Empty(fresh);
        Assert.Null(current);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_SuccessiveOneRowPages_ReuseOneCursorAtTheExactThreeRecordBoundary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        List<long?> during = [];
        List<long?> after = [];
        List<Guid> ids = [];

        // Act
        while (true)
        {
            using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
            {
                if (rows is null)
                {
                    break;
                }

                during.Add(execution.RetainedRecords);
                ids.Add((Guid)root.Value(rows[0], source.Metadata.FindProperty(nameof(CurrentRow.PublicId))!)!);
            }

            after.Add(execution.RetainedRecords);
        }

        var afterEnd = execution.RetainedRecords;

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids);
        Assert.Equal(new long?[] { 3L, 3L }, during);
        Assert.Equal(new long?[] { 1L, 1L }, after);
        Assert.Equal(0, afterEnd);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AFailedSuccessorMaterialization_TerminatesAndClearsTheSingleOwnedCursor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var materialization = new SuccessorMaterialization();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, "flat", materialization),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new CurrentScope
                {
                    Tenant = 1,
                    Graph = 7,
                });

            seed.AddRange(Row("flat", 101, IdFor(1), "before"), Row("flat", 102, IdFor(2), "second"));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            Source(host),
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        int? first;

        using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
        {
            first = rows?.Count;
        }

        var firstDecodes = materialization.Calls;
        materialization.ThrowNext = true;
        MySqlGraphRows<object?[]>? published = null;

        // Act
        var error = await Record.ExceptionAsync(async ()
            => published = await root.ReadAsync(execution, 1, cancellationToken));

        var afterFailure = execution.RetainedRecords;
        var readersAfterFailure = database.Probe.OpenReaders;
        using var terminal = await root.ReadAsync(execution, 1, cancellationToken);
        published?.Dispose();

        // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The successor unexpectedly succeeded."),
            cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, first); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, first);
        Assert.True(firstDecodes > 0);
        Assert.Equal(firstDecodes + 1, materialization.Calls);
        Assert.Same(materialization.Failure, error);
        Assert.Null(published);
        Assert.Null(terminal);
        Assert.Equal(0, afterFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, readersAfterFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }
}
