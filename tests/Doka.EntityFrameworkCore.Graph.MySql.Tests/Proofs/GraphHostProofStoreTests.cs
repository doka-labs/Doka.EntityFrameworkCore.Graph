namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the one native proof resolver used by protection and controlled Host saves.</summary>
public sealed class GraphHostProofStoreTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on the selected Testcontainers servers.</param>
    public GraphHostProofStoreTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses distinct and shared Host components on every selected native profile.</summary>
    public static TheoryData<string, bool> Compositions => GraphHostProofSaveTests.Compositions;

    /// <summary>Uses every selected native profile without changing its Host defaults.</summary>
    public static TheoryData<string> Targets => GraphHostProofSaveTests.Targets;

    /// <summary>Preserves the configured Host equality under emitted and interpreted expression execution.</summary>
    /// <param name="equal">Whether the independently allocated byte arrays have equal contents.</param>
    /// <param name="interpreted">Whether to interpret the configured expression instead of emitting code.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Compile_BinaryOwnerComparer_PreservesBytewiseEqualityAcrossExecutionModes(
        bool equal,
        bool interpreted
    )
    {
        // Arrange
        var model = new ModelBuilder();
        ConfigureBinaryOwner(model);
        var comparer = model
                .Entity<BinaryOwner>()
                .Property(row => row.Revision)
                .Metadata
                .GetValueComparer()
            ?? throw new InvalidOperationException("The configured binary owner comparer is missing.");

        var expression = (Expression<Func<byte[], byte[], bool>>)comparer.EqualsExpression;
        byte[] first = [1, 2];
        byte[] second = equal
            ? [1, 2]
            : [1, 3];

        // Act
        var actual = expression
            .Compile(preferInterpretation: interpreted)(first, second);

        // Assert
        Assert.Equal(equal, actual);
    }

    /// <summary>Uses actual column equality and complete stored addresses for opaque stamps.</summary>
    [Theory]
    [MemberData(nameof(Compositions))]
    public async Task CompareCurrentAsync_NativeStampComparisonAndOwnerIdentity_UseTheActualLockedRow(
        string target,
        bool combined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(
            _fixture,
            target,
            combined,
            cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(GraphHostSaveTestModel.Graph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var domain = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of(7L));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        scope.BindHostDefinitions([binding]);

        // Act
        var equal = await domain.Version.CompareCurrentAsync(
            scope,
            domain.Version.Property,
            "state-1001",
            cancellationToken);

        var unequal = await domain.Version.CompareCurrentAsync(
            scope,
            domain.Version.Property,
            "state-other",
            cancellationToken);

        var current = equal.Current ?? throw new InvalidOperationException("The seeded native owner is absent.");
        var first = new MySqlGraphHostProofStore.OwnerAddress(
            current.Owner.Metadata,
            current.Owner.Store,
            current.Owner.Database,
            current.Owner.Properties,
            current.Owner.Values);

        var foreign = new MySqlGraphHostProofStore.OwnerAddress(
            current.Owner.Metadata,
            current.Owner.Store,
            current.Owner.Database,
            current.Owner.Properties,
            [8L]);

        var sameOwner = await MySqlGraphHostProofStore.SameOwnerAsync(scope, first, current.Owner, cancellationToken);
        var foreignOwner = await MySqlGraphHostProofStore.SameOwnerAsync(
            scope,
            foreign,
            current.Owner,
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(equal.Matches);
        Assert.False(unequal.Matches);
        Assert.Equal("state-1001", current.Value);
        Assert.True(sameOwner);
        Assert.False(foreignOwner);
        Assert.Equal(combined, ReferenceEquals(domain.Version, domain.Incarnation));
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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

    /// <summary>Uses a genuine WP operand, all declared proofs and a bounded ordinary participation page.</summary>
    [Theory]
    [MemberData(nameof(Compositions))]
    public async Task ObserveSourceBeforeAsync_SourceBeforeMembership_IsSealedBeforeEffectsAndKeepsItsActualOwner(
        string target,
        bool union
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(
            _fixture,
            target,
            false,
            cancellationToken,
            sourceUnion: union);

        await using var context = database.CreateContext(tenant: 7);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<long, long, SimpleEdgeKey<long>>(
            binding,
            new SimpleEdgeKey<long>(11L, 11L, EdgeKind.Directed),
            new EdgeInput<long>(11L, 11L),
            default);

        var execution = new GraphExecutionScope(binding.Options, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(scope);
        await guard.ProtectAsync(ProofRequests(binding.HostBinding, 7L), cancellationToken);
        using var protection = await MySqlGraphWriteProtection.LocalAsync(scope, request, guard, cancellationToken);
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var read = await guard.OpenSourceReadAsync(protection, source, cancellationToken);
        var addresses = new[] { new MySqlGraphHostDomainProtection.SourceAddress(source, [101L]) };

        // Act
        var page = await guard.ObserveSourceBeforeAsync(read, addresses, cancellationToken);
        var count = page.Count;
        var member = page.Participates(0);
        var protectedProofs = read.Observations.Count;
        var sameOperand = ReferenceEquals(protection.GraphKey, read.GraphOperand);
        var edgeSource = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var wrongSource = Record.Exception(() => read.ValidateCurrent(scope, edgeSource));
        using var otherGuard = new MySqlGraphNativeProofGuard(scope);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var wrongGuard = Record.Exception(() => protection.ValidateSourceGuard(

            // ReSharper disable once AccessToDisposedClosure
            scope,

            // ReSharper disable once AccessToDisposedClosure
            otherGuard));

        // WHY: Release otherGuard before the following parent proof/frame finalization (var heldPage =
        // Record.Exception(guard.SealSourceBefore);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        otherGuard.Dispose();
        var heldPage = Record.Exception(guard.SealSourceBefore);
        page.Dispose();
        guard.SealSourceBefore();

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var currentRead = Record.Exception(() => read.ValidateCurrent(scope, source));
        var lateBefore = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await guard.ObserveSourceBeforeAsync(read, addresses, cancellationToken);
        });

        await guard.VerifyUnchangedAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        guard.Complete(scope);

        // WHY: The Act phase deliberately closes protection and guard before var expired = Record.Exception(() =>
        // read.ValidateCurrent(scope, source)); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var expired = Record.Exception(() => read.ValidateCurrent(scope, source));

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, count);
        Assert.True(member);
        Assert.Equal(
            union
                ? 2
                : 1,
            protectedProofs);

        Assert.IsType<GraphMutationRejectedException>(heldPage);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongSource)
                .Reason);

        Assert.IsType<InvalidOperationException>(wrongGuard);
        Assert.Null(currentRead);
        Assert.IsType<GraphMutationRejectedException>(lateBefore);
        Assert.IsType<ObjectDisposedException>(expired);
        Assert.True(sameOperand);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a different graph despite an otherwise shared binding and native session.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task LocalAsync_SourceAuthority_CannotRebindTheSameFrameToAnUnprotectedGraphOperand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (8)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `HostSaveOwners` (`Id`,`Revision`,`Incarnation`) VALUES (8,'other-owner',2001)""",
            cancellationToken);

        var access = context.Graph<GraphHostSaveTestModel.Graph>();
        var original = access
            .InGraph(7L)
            .Mutations()
            .Binding;

        var other = access
            .InGraph(8L)
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<long, long, SimpleEdgeKey<long>>(
            other,
            new SimpleEdgeKey<long>(11L, 11L, EdgeKind.Directed),
            new EdgeInput<long>(11L, 11L),
            default);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(original.Options, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            original.HostBinding,
            execution,
            facts,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(scope);
        await guard.ProtectAsync(ProofRequests(original.HostBinding, 7L), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.LocalAsync(scope, request, guard, cancellationToken);
        });

        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        guard.Complete(scope);

        // WHY: The Act phase deliberately closes guard and scope before await host.RollbackAsync(cancellationToken);
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(original.HostBinding, other.HostBinding);
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves native utf8mb4 aliases while binding all roots to one real operation operand.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task OpenSourceReadAsync_SourceAuthority_UsesNativeCaseInsensitiveScopeAndOneBorrowedOperand(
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

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `TextProofNodes` (`GraphId`,`Id`) VALUES ('Main',11)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<TextGraph>()
            .InGraph("mAiN")
            .Mutations()
            .Binding;

        var request = new GraphEdgeAddRequest<string, long, SimpleEdgeKey<long>>(
            binding,
            new SimpleEdgeKey<long>(11L, 11L, EdgeKind.Directed),
            new EdgeInput<long>(11L, 11L),
            default);

        var execution = new GraphExecutionScope(binding.Options, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(scope);
        await guard.ProtectAsync(ProofRequests(binding.HostBinding, "MAIN"), cancellationToken);
        using var protection = await MySqlGraphWriteProtection.LocalAsync(scope, request, guard, cancellationToken);
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);

        // Act
        var read = await guard.OpenSourceReadAsync(protection, source, cancellationToken);
        var page = await guard.ObserveSourceBeforeAsync(
            read,
            [new MySqlGraphHostDomainProtection.SourceAddress(source, ["Main", 11L])],
            cancellationToken);

        var participates = page.Participates(0);
        var sameOperand = ReferenceEquals(protection.GraphKey, read.GraphOperand);
        page.Dispose();
        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        guard.Complete(scope);

        // WHY: The Act phase deliberately closes protection, guard and scope before await
        // host.RollbackAsync(cancellationToken); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(participates);
        Assert.True(sameOperand);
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

    private static MySqlGraphHostDomainProtection.DomainRequest[] ProofRequests(
        GraphBinding binding,
        object graphKey
    )
    {
        var requests = new MySqlGraphHostDomainProtection.DomainRequest[binding.Descriptor.HostReadProofs.Count];

        for (var index = 0; index < requests.Length; index++)
        {
            // WHY: Initial protection captures the real full-range/header cohort before WP
            // discovers rows. The tests later obtain actual membership through SourceRead pages.
            requests[index] = new MySqlGraphHostDomainProtection.DomainRequest(
                binding,
                binding.Descriptor.HostReadProofs[index],
                GraphInstanceKey.FromTracked(binding.Descriptor.GraphKeyType, graphKey),
                []);
        }

        return requests;
    }

    private static void ConfigureBinary(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureBinaryOwner(model);
        model.HasGraph<BinaryGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<BinaryOwner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "binary-proof",
                proof => proof
                    .FromInstance<BinaryOwner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>());
        });
    }

    private static void ConfigureBinaryOwner(
        ModelBuilder model
    )
    {
        model
            .Entity<BinaryOwner>()
            .ToTable("BinaryProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<BinaryOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var revision = model
            .Entity<BinaryOwner>()
            .Property(row => row.Revision)
            .HasColumnType("varbinary(32)");

        // WHY: Pin Enumerable so C# 14 cannot insert Span conversions that the expression interpreter rejects.
        revision.Metadata.SetValueComparer(
            new ValueComparer<byte[]>(
                (first, second) => ReferenceEquals(first, second)
                    || (first != null && second != null && Enumerable.SequenceEqual(first, second)),
                value => value.Length,
                value => value));
    }

    private static void ConfigureConstant(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureBinaryOwner(model);
        var shape = GraphKey.Components(
            (ConstantGraphKey value) => new
            {
                value.Partition,
                value.GraphId,
            },
            parts => new ConstantGraphKey(parts.Partition, parts.GraphId));

        model.HasGraph<ConstantGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<BinaryOwner>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Partition = 7L,
                        GraphId = row.Id,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Partition = 7L,
                        row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Partition = 7L,
                        row.GraphId,
                    })
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<ConstantGraphKey>(
                "constant-proof",
                proof => proof
                    .FromInstance<BinaryOwner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>());
        });
    }

    private static void ConfigureText(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<TextOwner>()
            .ToTable("TextProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextOwner>()
            .Property(row => row.Id)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<TextOwner>()
            .Property(row => row.Revision)
            .HasMaxLength(80);

        model
            .Entity<TextNode>()
            .ToTable("TextProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<TextNode>()
            .Property(row => row.GraphId)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<TextEdge>()
            .ToTable("TextProofEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            });

        model
            .Entity<TextEdge>()
            .Property(row => row.GraphId)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<TextGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<TextOwner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<TextNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<TextEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<string>(
                "text-proof",
                proof => proof
                    .FromInstance<TextOwner>()
                    .Nodes<TextNode>()
                    .Edges<TextEdge>());
        });
    }

    private sealed class BinaryParameterMutation : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal int Mutations { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && command.CommandText.Contains("BinaryProofOwners", StringComparison.Ordinal)
                && command.CommandText.Contains("@expected", StringComparison.Ordinal))
            {
                for (var index = 0; index < command.Parameters.Count; index++)
                {
                    if (command.Parameters[index].Value is byte[] bytes)
                    {
                        bytes[0] = 99;
                        Mutations++;
                        Armed = false;
                        break;
                    }
                }
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Declares an explicit constant instance coordinate without a coarser proof-domain policy.</summary>
    public sealed class ConstantGraph : GraphAccess<ConstantGraphKey, long>;

    /// <summary>Preserves one explicit constant coordinate and one actual mapped graph coordinate.</summary>
    /// <param name="Partition">The explicit canonical partition coordinate.</param>
    /// <param name="GraphId">The mapped native graph coordinate.</param>
    public readonly record struct ConstantGraphKey(
        long Partition,
        long GraphId
    );

    /// <summary>Declares text graph domains whose native equality folds case.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextGraph : GraphAccess<string, long>;

    /// <summary>Owns a Host proof in a native case-insensitive text domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextOwner
    {
        /// <summary>Gets or sets its complete mapped domain.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets its opaque version.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets its nonreusing Host lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Provides nodes in the same actual text domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextNode
    {
        /// <summary>Gets or sets its complete graph domain.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets its typed node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Provides simple directed text-domain edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextEdge
    {
        /// <summary>Gets or sets its complete graph domain.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets its typed source identity.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets its typed target identity.</summary>
        public long ToId { get; set; }
    }

    /// <summary>Declares a Host-owned binary version with its own unchanged lifetime component.</summary>
    public sealed class BinaryGraph : GraphAccess<long, long>;

    /// <summary>Uses a deliberately shallow Host comparer to exercise proof snapshot ownership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryOwner
    {
        /// <summary>Gets or sets the actual complete native owner key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host's mutable binary version.</summary>
        public byte[] Revision { get; set; } = [];

        /// <summary>Gets or sets its suitable nonreusing Host lifetime.</summary>
        public long Incarnation { get; set; }
    }
}
