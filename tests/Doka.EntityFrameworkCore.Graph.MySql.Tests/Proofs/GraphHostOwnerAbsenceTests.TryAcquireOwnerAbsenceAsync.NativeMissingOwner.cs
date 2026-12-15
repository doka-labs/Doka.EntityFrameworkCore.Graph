namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>Retains real owner absence, including a component shared by zero-valued selected roles.</summary>
    [Theory]
    [MemberData(nameof(PresenceCases))]
    public async Task TryAcquireOwnerAbsenceAsync_NativeMissingOwner_IsNotATokenBaseline(
        string target,
        bool present,
        bool combined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, combined),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, present, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        var request = Request(binding);
        using var observation = database.Probe.Observe();

        // Act
        var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, request, cancellationToken);

        var retained = execution.RetainedRecords;

        if (receipt is not null)
        {
            await receipt.RequireAbsentAsync(frame, cancellationToken);
        }

        var exactRequest = receipt is null || ReferenceEquals(request, receipt.Request);
        receipt?.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(present, receipt is null); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(present, receipt is null);
        Assert.True(exactRequest);
        Assert.Equal(combined, ReferenceEquals(request.Storage.Version, request.Storage.Incarnation));
        Assert.Equal(
            present
                ? 0
                : 3,
            retained);

        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Holds each real missing private owner without allocating or initializing its row.</summary>
    [Theory]
    [MemberData(nameof(PrivateCases))]
    public async Task TryAcquireOwnerAbsenceAsync_MixedAndPrivateOwnerAbsence_DoesNotInitializeAnyComponent(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePrivate(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, true, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(PrivateAbsenceGraph));
        var request = Request(binding);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        using var observation = database.Probe.Observe();

        // Act
        var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, request, cancellationToken)
            ?? throw new InvalidOperationException("The selected private component has no initialized owner.");

        await receipt.RequireAbsentAsync(frame, cancellationToken);
        var exactRequest = ReferenceEquals(request, receipt.Request);
        receipt.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var privateCount = 0; and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var privateCount = 0;
        var tables = new HashSet<string>(StringComparer.Ordinal);

        foreach (var component in new[] { request.Proof.VersionOwner, request.Proof.IncarnationOwner })
        {
            if (component?.PrivateProofs is null)
            {
                continue;
            }

            var metadata = context.Model.FindEntityType(
                    GraphConstraintReconciler.ProofEntityName(binding.Descriptor.Identity, component.SourcePath))
                ?? throw new InvalidOperationException("The actual selected private table is missing.");

            var name = metadata.GetTableName()
                ?? throw new InvalidOperationException("The selected private owner is not table mapped.");

            if (!tables.Add(name))
            {
                continue;
            }

            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = host.GetDbTransaction();
            command.CommandText = $$"""
                SELECT COUNT(*) FROM {{
                    context
                        .GetService<ISqlGenerationHelper>()
                        .DelimitIdentifier(name, metadata.GetSchema())
                }}
                """;

            privateCount += Convert.ToInt32(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);
        }

        // Assert
        Assert.True(exactRequest);
        Assert.NotEmpty(tables);
        Assert.Equal(0, privateCount);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>A null component value is still a present owner and cannot issue an absence handle.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task TryAcquireOwnerAbsenceAsync_PresentOwnerWithANullSelectedValue_IsNotNativeRowAbsence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNullable,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, true, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NullableAbsenceGraph));
        var request = Request(binding);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);

        // Act
        var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, request, cancellationToken);

        var actual = await request.Storage.Version.ReadCurrentAsync(frame, cancellationToken);
        receipt?.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Null(receipt); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Null(receipt);
        Assert.NotNull(actual);
        Assert.Null(actual.Value);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Never publishes absence when the native catalog read or its independent cleanup fails.</summary>
    [Theory]
    [MemberData(nameof(FaultCases))]
    public async Task
        TryAcquireOwnerAbsenceAsync_FailedAbsenceAcquisition_RetainsOriginalPrimaryAndOrderedActualCleanup(
            string target,
            bool cancel
        )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cleanupCancellationToken);

        var managedFailure = new InvalidOperationException("Managed reader cannot supply native column facts.");
        var cleanupFailure = new IOException("Independent actual absence-catalog reader disposal failure.");
        var fault = new AbsenceCatalogFault(
            managedFailure,
            cleanupFailure,
            cancel
                ? provided
                : null);

        await using var context = database.CreateContext(interceptor: fault);
        await SeedAsync(context, false, cleanupCancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cleanupCancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        var request = Request(binding);
        MySqlGraphHostDomainProtection.OwnerAbsence? receipt = null;
        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => receipt =
                await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, request, cancellationToken));

        var recorded = boundary.CleanupFailures.ToArray();
        fault.Armed = false;
        await frame.CompensateAsync(
            failure ?? new InvalidOperationException("Expected actual read/cleanup failure."),
            cleanupCancellationToken);

        receipt?.Dispose();

        // WHY: The Act phase deliberately closes frame before await using var command = context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.GetDbTransaction();
        command.CommandText = "SELECT 1";
        var native = await command.ExecuteScalarAsync(cleanupCancellationToken);

        // Assert
        Assert.Null(receipt);
        Assert.True(fault.Reader is { ManagedReadCalls: 0, InnerDisposed: true });
        Assert.NotSame(managedFailure, failure);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Equal(cancel, provided.IsCancellationRequested);

        if (cancel)
        {
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanupFailure, Assert.Single(recorded));
            Assert.Same(cleanupFailure, Assert.Single(boundary.CleanupFailures));
        }
        else
        {
            Assert.Same(cleanupFailure, failure);
            Assert.Empty(recorded);
            Assert.Empty(boundary.CleanupFailures);
        }

        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.True(boundary.FinalTransactionActive);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
