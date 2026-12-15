namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Retains a genuine read primary and each later cleanup failure on the existing boundary.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_PageReadPrimary_SurvivesOriginalOwnerDisposalFailure(
        string target,
        bool canceled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var primary = new InvalidOperationException("actual mapped physical decoder failure");
        var cleanup = new InvalidOperationException("actual physical owner disposal failure");
        var decoder = new CodeFault(primary);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<PhysicalRow>()
                    .Property(row => row.Code)
                    .HasConversion(
                        new ValueConverter<NativeCode, string>(value => value.Value, value => decoder.Decode(value)));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var callback = new ReaderFault(
            "dispose",
            true,
            cleanup,
            canceled
                ? demand
                : null,
            payloadOnly: true);

        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]))
        {
            decoder.Armed = !canceled;
            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await cursor.ReadAsync(1, demand.Token);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native read succeeded."),
            cancellationToken);

        // Assert
        if (canceled)
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Same(primary, failure);
        }

        var cleanupFailure = Assert.Single(boundary.CleanupFailures);
        Assert.Same(cleanup, cleanupFailure);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Equal(0, callback.MaximumCalls);
        Assert.Equal(1, callback.PayloadCalls);
        Assert.True(callback.WrapperDisposed);
        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Rejects mutation of the same actual native array before publishing range or page authority.</summary>
    [Theory]
    [MemberData(nameof(RedirectCases))]
    public async Task AcquireAsync_InPlaceBinaryPrefix_ChangeCannotPublishARangeOrPage(
        string target,
        string stage,
        bool pageBoundary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new BinaryParameterMutation(stage, pageBoundary);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        byte[] caller = [1];
        var prefix = new Dictionary<IProperty, object?>
        {
            [Property(metadata, nameof(PhysicalRow.Scope))] = "ALPHA",
            [Property(metadata, nameof(PhysicalRow.Ordinal))] = 1,
            [Property(metadata, nameof(PhysicalRow.Token))] = caller,
        };

        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken);

            if (pageBoundary)
            {
                using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
                using var page = await cursor.ReadAsync(1, cancellationToken);
            }

            published = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        var transactionActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(callback.NativeCommand);
        Assert.Equal(new byte[] { 1 }, callback.Before);
        Assert.Equal(new byte[] { 2 }, callback.After);
        Assert.Same(callback.BeforeReference, callback.AfterReference);
        Assert.NotSame(caller, callback.BeforeReference);
        Assert.Equal(new byte[] { 1 }, caller);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Equal(0, callback.Executed);
        Assert.Equal(pageBoundary, boundary.HasQualifiedRollbackMarker);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(transactionActive);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Detaches a real binary command despite shallow snapshots and permissive Host equality.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ShallowProviderSnapshot_StillOwnsNativeBinaryCommandAndExpectedBytes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new BinaryParameterOwnership();
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var token = Property(metadata, nameof(PhysicalRow.Token));
        var shallow = new ValueComparer<byte[]>((left, right) => true, value => 0, value => value);

        var mapping = token
                .GetRelationalTypeMapping()
                .Clone(mappingInfo: null, providerValueComparer: shallow)
            ?? throw new InvalidOperationException("The actual cloned native binary mapping is absent.");

        byte[] caller = [1];
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var scope = Property(metadata, nameof(PhysicalRow.Scope));
        var sql = $$"""
            SELECT {{table.Column(token)}} FROM {{table.Address}}
            WHERE {{table.Column(scope)}} = @ownedScope AND {{table.Column(token)}} = @ownedBinary
            ORDER BY {{
                string.Join(", ", metadata.FindPrimaryKey()!.Properties.Select(property => table.Column(property)))
            }} LIMIT 1 FOR UPDATE
            """;

        bool found;
        bool extra;
        byte[]? actual = null;
        MySqlDataReader original;

        // Act
        using (await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            var dispatched = await MySqlGraphCommand.ReadProtectionAsync(
                frame.Lease,
                execution,
                sql,
                [
                    new MySqlGraphParameter("ownedBinary", mapping, caller, false),
                    new MySqlGraphParameter("ownedScope", scope.GetRelationalTypeMapping(), "ALPHA", false),
                ],
                cancellationToken);

            await using var returned = dispatched.Reader;
            original = dispatched.NativeReader
                ?? throw new InvalidOperationException("The actual original native binary reader is absent.");

            caller[0] = 255;
            found = await original.ReadAsync(cancellationToken);

            if (found)
            {
                actual = Assert.IsType<byte[]>(MySqlGraphValueReader.ReadValue(original, 0, mapping));
            }

            extra = await original.ReadAsync(cancellationToken);

            // WHY: Release returned before the following parent proof/frame finalization (await
            // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await returned.DisposeAsync();
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Same(shallow, mapping.ProviderValueComparer);
        Assert.Same(caller, shallow.Snapshot(caller));
        Assert.True(shallow.Equals([1], [2]));
        Assert.Equal(1, callback.Executed);
        Assert.True(callback.NativeCommand);
        Assert.Equal(new byte[] { 1 }, callback.Before);
        Assert.NotSame(caller, callback.CommandValue);
        Assert.Equal(new byte[] { 1 }, callback.CommandValue);
        Assert.Equal(new byte[] { 255 }, caller);
        Assert.True(found);
        Assert.False(extra);
        Assert.Equal(new byte[] { 1 }, actual);
        Assert.True(original.IsClosed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Rejects weaker native isolation before an empty physical read can certify absence.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ReadCommitted_EmptyRangeCannotPublishPhysicalRangeOrPageCapabilities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var rangePublished = false;
        var cursorPublished = false;
        var pageReturned = false;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "empty" },
                cancellationToken);

            rangePublished = true;
            using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
            cursorPublished = true;
            using var page = await cursor.ReadAsync(1, cancellationToken);
            pageReturned = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        var transactionActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(rangePublished);
        Assert.False(cursorPublished);
        Assert.False(pageReturned);
        Assert.DoesNotContain(database.Probe.Commands, command => IsPhysical(command.Sql));
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.False(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(transactionActive);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
