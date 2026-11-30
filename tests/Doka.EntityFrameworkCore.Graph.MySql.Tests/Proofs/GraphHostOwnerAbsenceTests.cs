namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates actual held owner-domain absence from proof baselines and Host-save permission.</summary>
public sealed class GraphHostOwnerAbsenceTests
{
    private static readonly long[] s_expectedLong70L = [70L];
    private static readonly long[] s_expectedLong0L = [0L];
    private static readonly long[] s_expectedLong70L80L = [70L, 80L];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on each selected native Testcontainers target.</param>
    public GraphHostOwnerAbsenceTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Checks missing/present owners and one physical component shared by both selected roles.</summary>
    public static TheoryData<string, bool, bool> PresenceCases
    {
        get
        {
            var result = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false, false);
                result.Add(targetValue.Alias, false, true);
                result.Add(targetValue.Alias, true, false);
                result.Add(targetValue.Alias, true, true);
            }

            return result;
        }
    }

    /// <summary>Checks an own write into the held missing domain against a disjoint own write.</summary>
    public static TheoryData<string, bool> EffectCases => GraphHostProofSaveTests.Compositions;

    /// <summary>Uses every accepted source/global/private/fixed selected-owner composition.</summary>
    public static TheoryData<string, string> PrivateCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[]
            {
                "mixed",
                "mixed-reverse",
                "mixed-global",
                "mixed-global-reverse",
                "private",
                "private-split",
                "global",
                "fixed",
            };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Checks binding, effect and release boundaries on the original native frame.</summary>
    public static TheoryData<string, string> LifetimeCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "replacement", "late", "disposed" };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates genuine request cancellation from independent real reader cleanup failure.</summary>
    public static TheoryData<string, bool> FaultCases => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks native text aliases and a literal canonical coordinate on independent physical keys.</summary>
    public static TheoryData<string, string> CompositeCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "empty", "ci-present", "ci-insert", "literal" };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Checks actual owner presence, scalar tokens and native equality against a Host-returned view.</summary>
    public static TheoryData<string, string> OwnerReaderCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "hide", "value", "comparison" };

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Checks actual requested-domain inclusion and retained physical-owner equality separately.</summary>
    public static TheoryData<string, bool> FalseOwnerCases => GraphHostProofSaveTests.Compositions;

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
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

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

    /// <summary>Rechecks the original absence shape after effects rather than creating a late baseline.</summary>
    [Theory]
    [MemberData(nameof(EffectCases))]
    public async Task RecordPossibleEffect_OwnEffect_CannotReplaceAMissingOwnerReceipt(
        string target,
        bool insertMissing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        using var receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                Request(binding),
                cancellationToken)
            ?? throw new InvalidOperationException("The actual owner was expected absent.");

        // Act
        boundary.RecordPossibleEffect();
        await ExecuteFrameAsync(
            frame,
            insertMissing
                ? "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (70,7,0,1007)"
                : "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
            cancellationToken);

        var failure =
            await Record.ExceptionAsync(async () => await receipt.RequireAbsentAsync(frame, cancellationToken));

        if (failure is not null)
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes receipt and frame before var missingCount = await context and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var missingCount = await context
            .Set<Owner>()
            .CountAsync(row => row.Id == 7, cancellationToken);

        var independentCount = await context
            .Set<Owner>()
            .CountAsync(row => row.Id == 11, cancellationToken);

        // Assert
        if (insertMissing)
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.True(boundary.MarkerRolledBack);
        }
        else
        {
            Assert.Null(failure);
            Assert.Null(boundary.PrimaryFailure);
        }

        Assert.Equal(0, missingCount);
        Assert.Equal(
            insertMissing
                ? 0
                : 1,
            independentCount);

        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Protects the actual complete graph-domain index gap without guessing a missing physical PK.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ActualMissingDomainGap_BlocksMatchingInsertButNotDisjointGraph(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        using var receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                Request(binding),
                cancellationToken)
            ?? throw new InvalidOperationException("The actual owner was expected absent.");

        await using var unopened = database.CreateContext();
        await using var writer = new MySqlConnection(
            unopened.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string missingInsert =
            "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (77,7,0,1007)";

        // Act
        var blocked =
            await Record.ExceptionAsync(async () => await ExecuteAsync(writer, missingInsert, cancellationToken));

        var independent = await ExecuteAsync(
            writer,
            "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
            cancellationToken);

        await receipt.RequireAbsentAsync(frame, cancellationToken);

        // WHY: Release receipt before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.CommitAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        var afterRelease = await ExecuteAsync(writer, missingInsert, cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(1, independent);
        Assert.Equal(1, afterRelease);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.FinalIdentityVerified);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Invalidates forward receipt use even after genuine same-epoch marker compensation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RecordPossibleEffect_ReconciledAbsenceReceipt_CannotRefreshIntoAnotherOperation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        using var receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                Request(binding),
                cancellationToken)
            ?? throw new InvalidOperationException("The actual owner was expected absent.");

        var primary = new InvalidOperationException("Original unrelated Host effect failure.");

        // Act
        boundary.RecordPossibleEffect();
        await ExecuteFrameAsync(
            frame,
            "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
            cancellationToken);

        await frame.CompensateAsync(primary, cancellationToken);
        var witness = await MySqlGraphMutationWitness.CaptureAsync(frame, cancellationToken)
            ?? throw new InvalidOperationException("The original cleanup witness must be available.");

        var result = await receipt.ReconcileRollbackAsync(frame, boundary, witness, cancellationToken);
        var rejected =
            await Record.ExceptionAsync(async () => await receipt.RequireAbsentAsync(frame, cancellationToken));

        // WHY: The Act phase deliberately closes receipt and frame before var restored = await context and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var restored = await context
            .Set<Owner>()
            .CountAsync(row => row.Id == 11, cancellationToken);

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.NativeLocksRetained, result);
        Assert.IsType<InvalidOperationException>(rejected);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, restored);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(PrivateAbsenceGraph));
        var request = Request(binding);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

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
                    GraphConstraintReconciler.ProofEntityName(
                        binding.Descriptor.Identity,
                        component.SourcePath))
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
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NullableAbsenceGraph));
        var request = Request(binding);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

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

    /// <summary>Never borrows absence across another binding, a later acquisition or disposed state.</summary>
    [Theory]
    [MemberData(nameof(LifetimeCases))]
    public async Task Dispose_OriginalAbsenceLifetime_DoesNotWidenOrRefresh(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        var request = Request(binding);
        using var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, request, cancellationToken)
            ?? throw new InvalidOperationException("The original actual owner must be missing.");

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (mode is "disposed")
            {
                // WHY: This explicit receipt.Dispose call is the lifecycle action whose completion/failure or
                // immediate rejection is observed; lexical cleanup cannot replace that timed test action.
                // ReSharper disable once DisposeOnUsingVariable
                receipt.Dispose();
                await receipt.RequireAbsentAsync(frame, cancellationToken);
            }
            else
            {
                var candidate = request;

                if (mode is "replacement")
                {
                    candidate = Request(GraphBinding.Create(context, typeof(AbsenceGraph)));
                }
                else
                {
                    boundary.RecordPossibleEffect();
                    await ExecuteFrameAsync(
                        frame,
                        "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
                        cancellationToken);
                }

                using var late = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                    frame,
                    candidate,
                    cancellationToken);
            }
        });

        // WHY: Receipt is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();
        await frame.CompensateAsync(
            failure ?? new InvalidOperationException("Expected original lifetime rejection."),
            cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (if (mode is "late")); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        if (mode is "late")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }
        else if (mode is "disposed")
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
        }

        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Equal(mode is "late", boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        var request = Request(binding);
        MySqlGraphHostDomainProtection.OwnerAbsence? receipt = null;
        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                request,
                cancellationToken));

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

    /// <summary>Uses actual native domain equality rather than CLR keys or an invented missing physical PK.</summary>
    [Theory]
    [MemberData(nameof(CompositeCases))]
    public async Task TryAcquireOwnerAbsenceAsync_CompleteOwnerDomain_PreservesLiteralsAndNativeTextAliases(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `CompositeAbsenceOwners` (`RowId`,`GraphId`,`Version`,`Incarnation`)
            VALUES (10,'Alpha',0,1001),(90,'Zulu',0,1009)
            """,
            cancellationToken);

        if (mode is "ci-present")
        {
            await context.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `CompositeAbsenceOwners` (`RowId`,`GraphId`,`Version`,`Incarnation`)
                VALUES (70,'mAiN',0,1007)
                """,
                cancellationToken);
        }

        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(CompositeAbsenceGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var key = new CompositeDomain(
            mode is "literal"
                ? 2L
                : 1L,
            "MAIN");

        var request = new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(key), []);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        MySqlGraphHostDomainProtection.OwnerAbsence? receipt = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                request,
                cancellationToken);

            if (receipt is not null)
            {
                if (mode is "ci-insert")
                {
                    boundary.RecordPossibleEffect();
                    await ExecuteFrameAsync(
                        frame,
                        """
                        INSERT INTO `CompositeAbsenceOwners` (`RowId`,`GraphId`,`Version`,`Incarnation`)
                        VALUES (77,'mAiN',0,1007)
                        """,
                        cancellationToken);
                }

                await receipt.RequireAbsentAsync(frame, cancellationToken);
            }
        });

        if (failure is not null)
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        receipt?.Dispose();

        // WHY: The Act phase deliberately closes frame before var actual = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var actual = await context
            .Set<CompositeOwner>()
            .Where(row => row.GraphId == "MAIN")
            .Select(row => row.RowId)
            .ToArrayAsync(cancellationToken);

        var graphKey = proof.OwnerSource?.GraphKey
            ?? throw new InvalidOperationException("The actual composite owner graph shape is missing.");

        // Assert
        Assert.NotNull(graphKey.Components[0].Literal);
        Assert.Equal(2, graphKey.Components.Count);
        Assert.Equal(
            "utf8mb4_unicode_ci",
            binding.Descriptor.NativeFacts?.Properties.Single(property =>
                    property.EntityName == typeof(CompositeOwner).FullName && property.PropertyName == "GraphId")
                .Collation);

        if (mode is "literal" or "ci-insert")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.Empty(actual);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(mode is "ci-present", receipt is null);
            Assert.Equal(
                mode is "ci-present"
                    ? s_expectedLong70L
                    : [],
                actual);
        }

        Assert.Equal(mode is "ci-insert", boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a different real scope from borrowing the original missing-owner locks.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RequireAbsentAsync_AnotherNativeFrame_CannotBorrowAnExistingAbsenceReceipt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        using var receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                Request(binding),
                cancellationToken)
            ?? throw new InvalidOperationException("The actual owner must be absent.");

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var otherBinding = GraphBinding.Create(otherContext, typeof(AbsenceGraph));
        var otherExecution = new GraphExecutionScope(
            otherBinding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var other = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        other.BindHostDefinitions([otherBinding]);

        // Act
        var rejected =
            await Record.ExceptionAsync(async () => await receipt.RequireAbsentAsync(other, cancellationToken));

        await receipt.RequireAbsentAsync(frame, cancellationToken);

        // WHY: Release receipt before the following parent proof/frame finalization (await
        // other.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();
        await other.CompleteAsync(cancellationToken);

        // WHY: Release other before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        await other.DisposeAsync();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.IsType<InvalidOperationException>(rejected); and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
        // Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(rejected);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(otherBoundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Null(otherBoundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(otherBoundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A Host wrapper cannot supply selected-owner absence, token values or native comparison truth.</summary>
    [Theory]
    [MemberData(nameof(OwnerReaderCases))]
    public async Task TryAcquireOwnerAbsenceAsync_HostReader_CannotReplaceGenuineOwnerPresenceValuesOrNativeComparison(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fault = new HiddenOwnerFault(mode);
        await using var context = database.CreateContext(interceptor: fault);
        await SeedAsync(context, true, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        var request = Request(binding);
        MySqlGraphHostDomainProtection.OwnerAbsence? receipt = null;
        MySqlGraphHostProofStore.CurrentComponent? current = null;
        MySqlGraphHostProofStore.CurrentComparison? comparison = null;
        fault.Armed = true;

        // Act
        if (mode is "hide")
        {
            receipt = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                frame,
                request,
                cancellationToken);
        }
        else if (mode is "value")
        {
            current = await request.Storage.Version.ReadCurrentAsync(frame, cancellationToken);
        }
        else
        {
            comparison = await request.Storage.Version.CompareCurrentAsync(
                frame,
                request.Storage.Version.Property,
                999L,
                cancellationToken);

            current = comparison.Current;
        }

        fault.Armed = false;
        receipt?.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var actual = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var actual = await context
            .Set<Owner>()
            .Where(row => row.Id == 7)
            .Select(row => row.Revision)
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Null(receipt);

        if (mode is not "hide")
        {
            Assert.NotNull(current);
            Assert.Equal(0L, current.Value);
        }

        if (mode is "comparison")
        {
            Assert.NotNull(comparison);
            Assert.False(comparison.Matches);
        }

        Assert.NotNull(fault.Reader);
        Assert.Equal(0, fault.Reader.ManagedReadCalls);
        Assert.Equal(0, fault.Reader.ManagedValueCalls);
        Assert.Equal(0, fault.Reader.ManagedComparisonCalls);
        Assert.Equal(s_expectedLong0L, actual);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A returned reader cannot invent a row for false native full-tuple and domain predicates.</summary>
    [Theory]
    [MemberData(nameof(FalseOwnerCases))]
    public async Task ContainsOwnerAsync_HostReader_CannotInventNativeOwnerContainmentOrPhysicalIdentity(
        string target,
        bool contains
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fault = new HiddenOwnerFault("existence");
        await using var context = database.CreateContext(interceptor: fault);
        await SeedAsync(context, true, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        var first = Request(binding)
            .Storage.Version;

        var second = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(8L),
            []).Storage.Version;

        var firstCurrent = await first.ReadCurrentAsync(frame, cancellationToken)
            ?? throw new InvalidOperationException("The first actual native owner must exist.");

        var secondCurrent = await second.ReadCurrentAsync(frame, cancellationToken)
            ?? throw new InvalidOperationException("The second actual native owner must exist.");

        fault.Armed = true;

        // Act
        var matched = contains
            ? await second.ContainsOwnerAsync(frame, firstCurrent.Owner, cancellationToken)
            : await MySqlGraphHostProofStore.SameOwnerAsync(
                frame,
                firstCurrent.Owner,
                secondCurrent.Owner,
                cancellationToken);

        fault.Armed = false;
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var actual = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var actual = await context
            .Set<Owner>()
            .Where(row => row.Id == 7 || row.Id == 8)
            .Select(row => row.RowId)
            .OrderBy(value => value)
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.False(matched);
        Assert.NotNull(fault.Reader);
        Assert.Equal(0, fault.Reader.ManagedReadCalls);
        Assert.Equal(s_expectedLong70L80L, actual);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static MySqlGraphHostDomainProtection.DomainRequest Request(
        GraphBinding binding
    ) => new(binding, binding.Descriptor.HostReadProofs.Single(), GraphInstanceKey.Of(7L), []);

    private static Task<int> SeedAsync(
        DbContext context,
        bool present,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        present
            ? """
            INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`)
            VALUES (60,6,0,1006),(70,7,0,1007),(80,8,0,1008),(100,10,0,1010)
            """
            : """
            INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`)
            VALUES (60,6,0,1006),(80,8,0,1008),(100,10,0,1010)
            """,
        cancellationToken);

    private static async Task ExecuteFrameAsync(
        MySqlGraphMutationScope frame,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = frame.Lease.NativeConnection.CreateCommand();
        command.Transaction = frame.Lease.NativeTransaction as MySqlTransaction
            ?? throw new InvalidOperationException("The actual native Host transaction is missing.");

        command.CommandText = sql;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        bool combined
    )
    {
        ConfigureTables(model);
        model.HasGraph<AbsenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<Owner>(owner =>
            {
                owner
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision);

                if (combined)
                {
                    owner.HasIncarnation(row => row.Revision);
                }
                else
                {
                    owner.HasIncarnation(row => row.Incarnation);
                }
            });

            graph.HostNodes<Node>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>(
                "actual-owner",
                proof => proof
                    .FromInstance<Owner>()
                    .HostNodes<Node>());
        });
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("AbsenceOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.RowId);

        model
            .Entity<Owner>()
            .Property(row => row.RowId)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("AbsenceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private static void ConfigureComposite(
        ModelBuilder model
    )
    {
        model
            .Entity<CompositeOwner>()
            .ToTable("CompositeAbsenceOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.RowId);

        model
            .Entity<CompositeOwner>()
            .Property(row => row.RowId)
            .ValueGeneratedNever();

        model
            .Entity<CompositeOwner>()
            .Property(row => row.GraphId)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<CompositeNode>()
            .ToTable("CompositeAbsenceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .Property(row => row.GraphId)
            .HasMaxLength(40)
            .UseCollation("utf8mb4_unicode_ci");

        var shape = GraphKey.Components(
            (CompositeDomain key) => new
            {
                key.Tenant,
                key.Id,
            },
            parts => new CompositeDomain(parts.Tenant, parts.Id));

        model.HasGraph<CompositeAbsenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CompositeOwner>(owner => owner
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Tenant = 1L,
                        Id = row.GraphId,
                    })
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeNode>(node => node
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        row.Tenant,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<CompositeDomain>(
                "complete-native-domain",
                proof => proof
                    .FromInstance<CompositeOwner>()
                    .HostNodes<CompositeNode>());
        });
    }

    private static void ConfigureNullable(
        ModelBuilder model
    )
    {
        ConfigureTables(model);
        model.HasGraph<NullableAbsenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<Owner>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.NullableRevision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Node>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>(
                "nullable-value",
                proof => proof
                    .FromInstance<Owner>()
                    .HostNodes<Node>());
        });
    }

    private static void ConfigurePrivate(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureTables(model);
        model.HasGraph<PrivateAbsenceGraph>(graph =>
        {
            graph.IsDirected();

            if (mode is "fixed")
            {
                graph.FixedInstance(7L);
            }
            else
            {
                graph.Instances<Owner>(owner =>
                {
                    owner.HasGraphKey(row => row.Id);

                    if (mode is "mixed" or "mixed-global")
                    {
                        owner.HasVersion(row => row.Revision);
                    }

                    if (mode is "mixed-reverse" or "mixed-global-reverse")
                    {
                        owner.HasIncarnation(row => row.Incarnation);
                    }

                    if (mode is "mixed" or "mixed-reverse" or "private" or "private-split")
                    {
                        owner.PrivateProofs(proof =>
                        {
                            if (mode is "mixed-reverse" or "private" or "private-split")
                            {
                                proof.Version();
                            }

                            if (mode is "mixed" or "private")
                            {
                                proof.Incarnation();
                            }

                            proof.ToTable("AbsenceSourcePrivate");
                        });
                    }
                });
            }

            graph.HostNodes<Node>(node =>
            {
                node.HasNodeKey(row => row.Id);

                if (mode is not "fixed")
                {
                    node.HasGraphKey(row => row.GraphId);
                }
            });

            if (mode is "mixed-global" or "mixed-global-reverse" or "private-split" or "global" or "fixed")
            {
                graph.PrivateInstanceProofs(proof =>
                {
                    if (mode is "mixed-global-reverse" or "global" or "fixed")
                    {
                        proof.Version();
                    }

                    if (mode is "mixed-global" or "private-split" or "global" or "fixed")
                    {
                        proof.Incarnation();
                    }

                    proof.ToTable("AbsenceGlobalPrivate");
                });
            }

            graph.HasHostReadProof<long>(
                "missing-private",
                proof =>
                {
                    if (mode is "global" or "fixed")
                    {
                        proof.FromPrivateInstance();
                    }
                    else
                    {
                        proof.FromInstance<Owner>();
                    }

                    proof.HostNodes<Node>();
                });
        });
    }

    /// <summary>Keeps the real native owner query and returns only an untrusted managed reader view.</summary>
    private sealed class HiddenOwnerFault : DbCommandInterceptor
    {
        private readonly string _mode;

        public HiddenOwnerFault(
            string mode
        )
        {
            _mode = mode;
        }

        internal bool Armed { get; set; }
        internal HiddenOwnerReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            var prefix = _mode is "existence"
                ? "SELECT 1 FROM `AbsenceOwners`"
                : "SELECT `RowId`, `Revision`";

            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(prefix, StringComparison.Ordinal))
            {
                Reader = new HiddenOwnerReader(result, _mode);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Cannot supply native truth; forwarding retains only the actual independent cleanup owner.</summary>
    private sealed class HiddenOwnerReader : ForwardingDbDataReader
    {
        private readonly string _mode;

        public HiddenOwnerReader(
            DbDataReader inner,
            string mode
        )
            : base(inner)
        {
            _mode = mode;
        }

        internal int ManagedReadCalls { get; private set; }
        internal int ManagedValueCalls { get; private set; }
        internal int ManagedComparisonCalls { get; private set; }

        /// <inheritdoc />
        public override bool Read()
        {
            ManagedReadCalls++;

            return _mode is "existence"
                ? ManagedReadCalls == 1
                : _mode is not "hide" && Inner.Read();
        }

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ManagedReadCalls++;

            return _mode switch
            {
                "existence" => Task.FromResult(ManagedReadCalls == 1),
                "hide" => Task.FromResult(false),
                _ => Inner.ReadAsync(cancellationToken),
            };
        }

        /// <inheritdoc />
        public override long GetInt64(
            int ordinal
        )
        {
            ManagedValueCalls++;

            return ordinal == 1 && _mode is "value"
                ? 999L
                : Inner.GetInt64(ordinal);
        }

        /// <inheritdoc />
        public override object GetValue(
            int ordinal
        )
        {
            ManagedValueCalls++;

            return ordinal == 1 && _mode is "value"
                ? 999L
                : Inner.GetValue(ordinal);
        }

        /// <inheritdoc />
        public override bool GetBoolean(
            int ordinal
        )
        {
            ManagedComparisonCalls++;

            return _mode is "comparison" || Inner.GetBoolean(ordinal);
        }
    }

    /// <summary>Changes only independent cleanup ownership after the actual native catalog execution.</summary>
    private sealed class AbsenceCatalogFault : DbCommandInterceptor
    {
        private readonly Exception _cleanupFailure;
        private readonly Exception _managedFailure;
        private readonly CancellationTokenSource? _provided;

        public AbsenceCatalogFault(
            Exception managedFailure,
            Exception cleanupFailure,
            CancellationTokenSource? provided
        )
        {
            _managedFailure = managedFailure;
            _cleanupFailure = cleanupFailure;
            _provided = provided;
        }

        internal bool Armed { get; set; }
        internal AbsenceFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith("SELECT r.positionId, c.COLUMN_TYPE", StringComparison.Ordinal))
            {
                Reader = new AbsenceFaultReader(result, _managedFailure, _cleanupFailure);
                _provided?.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Uses the shared ordinary forwarding foundation and owns only explicit test fault behavior.</summary>
    private sealed class AbsenceFaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception _cleanupFailure;
        private readonly Exception _managedFailure;

        public AbsenceFaultReader(
            DbDataReader inner,
            Exception managedFailure,
            Exception cleanupFailure
        )
            : base(inner)
        {
            _managedFailure = managedFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal int ManagedReadCalls { get; private set; }
        internal bool InnerDisposed { get; private set; }

        /// <inheritdoc />
        public override bool Read()
        {
            ManagedReadCalls++;

            throw _managedFailure;
        }

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ManagedReadCalls++;

            return Task.FromException<bool>(_managedFailure);
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();
            InnerDisposed = true;

            throw _cleanupFailure;
        }

        /// <inheritdoc />
        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                Inner.Dispose();
                InnerDisposed = true;

                throw _cleanupFailure;
            }
        }
    }

    /// <summary>Supplies the selected private-owner composition without exposing storage assumptions.</summary>
    public sealed class PrivateAbsenceGraph : GraphAccess<long, long>;

    /// <summary>Checks a nullable mapped value independently of physical owner existence.</summary>
    public sealed class NullableAbsenceGraph : GraphAccess<long, long>;

    /// <summary>Names the complete composite canonical graph identity.</summary>
    /// <param name="Tenant">The literal-selected canonical tenant coordinate.</param>
    /// <param name="Id">The mapped native text graph coordinate.</param>
    public sealed record CompositeDomain(
        long Tenant,
        string Id
    );

    /// <summary>Uses a canonical coordinate tuple independently of native physical owner addresses.</summary>
    public sealed class CompositeAbsenceGraph : GraphAccess<CompositeDomain, long>;

    /// <summary>Uses an independent physical owner PK and one native text scope coordinate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeOwner
    {
        /// <summary>Gets or sets the independent native owner locator.</summary>
        public long RowId { get; set; }

        /// <summary>Gets or sets the mapped canonical text scope.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets the Host-owned version.</summary>
        public long Version { get; set; }

        /// <summary>Gets or sets the Host-owned incarnation.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies the full canonical scope independently of the owner's literal coordinate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode
    {
        /// <summary>Gets or sets the native and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete canonical tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the native text graph coordinate.</summary>
        public string GraphId { get; set; } = string.Empty;
    }

    /// <summary>Provides the actual typed definition without making the Host owner inherit GraphAccess.</summary>
    public sealed class AbsenceGraph : GraphAccess<long, long>;

    /// <summary>Separates the physical PK from the complete canonical graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the independent physical locator.</summary>
        public long RowId { get; set; }

        /// <summary>Gets or sets the canonical graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-owned version, including the valid scalar zero.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets a nullable Host component independently of physical row presence.</summary>
        public long? NullableRevision { get; set; }

        /// <summary>Gets or sets the independently selected lifetime component.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies an ordinary explicitly covered structural source for the owner declaration.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the physical and canonical node identifier.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }
    }
}
