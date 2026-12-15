namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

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
            binding.Descriptor.NativeFacts?.Properties.Single(property
                    => property.EntityName == typeof(CompositeOwner).FullName && property.PropertyName == "GraphId")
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
}
