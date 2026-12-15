namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Expires both the handle and already borrowed witnesses after native marker compensation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_CompensatedScope_CannotReuseAPreviouslyBorrowedWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var witness = protection.Witnesses[0];
        var primary = new InvalidOperationException("The Host callback failed.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);
        var handleFailure = Record.Exception(protection.Validate);
        var valueFailure = Record.Exception(() => witness.CurrentVersion);

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (Assert.IsType<InvalidOperationException>(handleFailure);); automatic scope cleanup occurs too
        // late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(handleFailure);
        Assert.IsType<InvalidOperationException>(valueFailure);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.Empty(facts.CleanupFailures);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reconciles actual existing locks after marker rollback without reviving forward witnesses.</summary>
    [Theory]
    [MemberData(nameof(RollbackParticipantCases))]
    public async Task CompensateAsync_HostProtection_ReconcilesSameEpochLocksAfterActualMarkerRollback(
        string target,
        bool preMarkerRead
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        long? priorRevision = null;

        if (preMarkerRead)
        {
            // WHY: This is a real explicit Host InnoDB read before Graph creates its marker.
            // The contrasting case performs no table read before the otherwise identical scope.
            priorRevision = await context
                .Set<Owner>()
                .AsNoTracking()
                .Where(row => row.Id == 7)
                .Select(row => row.Revision)
                .SingleAsync(cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var forwardWitness = protection.Witnesses[0];
        var primary = new InvalidOperationException("Fail after locking existing Host domains.");
        await using var writerContext = database.CreateContext();
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string insert = "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (702,7)";
        await using var rowProbe = writer.CreateCommand();
        rowProbe.CommandText = "SELECT `DomainId` FROM `HostProofBarriers` WHERE `Id` = 702";
        var before = await rowProbe.ExecuteScalarAsync(cancellationToken);

        // Act
        await scope.CompensateAsync(primary, cancellationToken);
        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        var result = await protection.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        var forward = Record.Exception(protection.Validate);
        var scalar = Record.Exception(() => _ = forwardWitness.CurrentVersion);
        var held = !boundary.GatesReleased;
        var blocked = await Record.ExceptionAsync(async () => await ExecuteAsync(writer, insert, cancellationToken));
        var afterFirst = await rowProbe.ExecuteScalarAsync(cancellationToken);

        // WHY: The Act phase deliberately closes protection and scope before await
        // host.CommitAsync(cancellationToken); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();

        // WHY: Act closes the scope before the commit and assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        int? released = null;
        var releaseFailure = await Record.ExceptionAsync(async () =>
        {
            released = await ExecuteAsync(writer, insert, cancellationToken);
        });

        var afterRelease = await rowProbe.ExecuteScalarAsync(cancellationToken);
        _output.WriteLine(
            "Pre-marker InnoDB read={0}; actual revision=[{1}]",
            preMarkerRead,

            // WHY: The argument is a revision number or a text marker; '??' has no common type for them.
            // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
            priorRevision is { } value
                ? value
                : "not read");

        _output.WriteLine(
            "Marker created={0}; rolledBack={1}; released={2}; row before=[{3}]; "
            + "after first=[{4}]; after Host release=[{5}]; first error={6}; final error={7}",
            boundary.MarkerCreated,
            boundary.MarkerRolledBack,
            boundary.MarkerReleased,
            before ?? "absent",
            afterFirst ?? "absent",
            afterRelease ?? "absent",
            blocked is MySqlException nativeFirst
                ? nativeFirst.Number
                : blocked?.GetType()
                    .Name
                ?? "none",
            releaseFailure is MySqlException nativeFinal
                ? nativeFinal.Number
                : releaseFailure?.GetType()
                    .Name
                ?? "none");

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.NativeLocksRetained, result);
        Assert.Equal(
            preMarkerRead
                ? 0L
                : null,
            priorRevision);

        Assert.True(boundary.MarkerCreated);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.True(held);
        Assert.Null(before);
        Assert.Null(afterFirst);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Null(releaseFailure);
        Assert.Equal(1, released);
        Assert.Equal(7L, Convert.ToInt64(afterRelease, CultureInfo.InvariantCulture));
        Assert.True(witness.Active);
        Assert.Null(witness.AddressFailure);
        Assert.IsType<InvalidOperationException>(forward);
        Assert.IsType<ObjectDisposedException>(scalar);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
