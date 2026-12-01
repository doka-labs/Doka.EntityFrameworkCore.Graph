namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofStoreTests
{
    /// <summary>Preserves actual row absence and never initializes an owner as a side effect of reading it.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadCurrentAsync_MissingNativeOwner_RemainsMissingAfterACurrentRead(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        await context.Database.ExecuteSqlRawAsync("DELETE FROM `HostSaveOwners`", cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(GraphHostSaveTestModel.Graph));
        var domain = MySqlGraphHostProofStore.Bind(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(7L));

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        scope.BindHostDefinitions([binding]);

        // Act
        var current = await domain.Version.ReadCurrentAsync(scope, cancellationToken);
        var comparison = await domain.Version.CompareCurrentAsync(
            scope,
            domain.Version.Property,
            "state-1001",
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before var rows = await GraphHostSaveTestModel.ScalarAsync(
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var rows = await GraphHostSaveTestModel.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners`",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(current);
        Assert.Null(comparison.Current);
        Assert.False(comparison.Matches);
        Assert.Equal(0, rows);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Detaches returned binary stamps even when the actual Host comparer snapshots by reference.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadCurrentAsync_AShallowHostBinaryComparer_CannotMutateARetainedNativeStamp(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureBinary,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var mutation = new BinaryParameterMutation();
        await using var context = database.CreateContext(interceptor: mutation);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `BinaryProofOwners` (`Id`,`Revision`,`Incarnation`) VALUES (7,0x010203,1001)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(BinaryGraph));
        var domain = MySqlGraphHostProofStore.Bind(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(7L));

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        scope.BindHostDefinitions([binding]);

        // Act
        var current = await domain.Version.ReadCurrentAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The seeded binary owner is absent.");

        var exposed = (byte[])current.Value!;
        exposed[0] = 99;
        var retained = (byte[])current.Value!;
        var comparison = await domain.Version.CompareCurrentAsync(scope, current.Property, retained, cancellationToken);
        mutation.Armed = true;
        var changedParameter = await Record.ExceptionAsync(async () =>
        {
            _ = await domain.Version.CompareCurrentAsync(scope, current.Property, retained, cancellationToken);
        });

        if (changedParameter is { } rejection)
        {
            await scope.CompensateAsync(rejection, CancellationToken.None);
        }
        else
        {
            await scope.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.NotSame(exposed, retained);
        Assert.Equal(new byte[] { 1, 2, 3 }, retained);
        Assert.True(comparison.Matches);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(changedParameter)
                .Reason);

        Assert.Equal(1, mutation.Mutations);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Uses native utf8mb4 equality when two CLR domains address the same physical owner.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadCurrentAsync_NativeCaseInsensitiveOwnerAliases_ShareTheActualPhysicalTuple(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureText,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `TextProofOwners` (`Id`,`Revision`,`Incarnation`) VALUES ('Main','opaque',1001)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(TextGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var lower = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of("main"));
        var upper = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of("MAIN"));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        scope.BindHostDefinitions([binding]);

        // Act
        var first = await lower.Version.ReadCurrentAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The lower-case native owner alias did not resolve.");

        var second = await upper.Version.ReadCurrentAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The upper-case native owner alias did not resolve.");

        var requested = new MySqlGraphHostProofStore.OwnerAddress(
            first.Owner.Metadata,
            first.Owner.Store,
            first.Owner.Database,
            first.Owner.Properties,
            ["mAiN"]);

        var same = await MySqlGraphHostProofStore.SameOwnerAsync(scope, first.Owner, second.Owner, cancellationToken);
        var sameRequested = await MySqlGraphHostProofStore.SameOwnerAsync(
            scope,
            requested,
            second.Owner,
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.NotEqual(lower.DomainKey.UntypedValue, upper.DomainKey.UntypedValue);
        Assert.Equal("Main", first.Owner.Values[0]);
        Assert.Equal("Main", second.Owner.Values[0]);
        Assert.True(same);
        Assert.True(sameRequested);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not authorize a different graph merely because an owner's mapped scope is constant.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadCurrentAsync_AConstantScopeComponent_RejectsADifferentCanonicalGraphOperand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureConstant,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `BinaryProofOwners` (`Id`,`Revision`,`Incarnation`) VALUES (7,0x010203,1001)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(ConstantGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var original = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of(new ConstantGraphKey(7L, 7L)));
        var other = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of(new ConstantGraphKey(8L, 7L)));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        scope.BindHostDefinitions([binding]);

        // Act
        var current = await original.Version.ReadCurrentAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The actual constant-scope owner is absent.");

        var same = await original.Version.ContainsOwnerAsync(scope, current.Owner, cancellationToken);
        var wrong = await other.Version.ContainsOwnerAsync(scope, current.Owner, cancellationToken);
        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(same);
        Assert.False(wrong);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
