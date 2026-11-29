namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native column-domain capabilities independently of logical participation or proof data.</summary>
public sealed class GraphNativeColumnDomainTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphNativeColumnDomainTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses each selected real native profile.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var cases = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Changes genuine installed facets without changing the retained model declaration.</summary>
    public static TheoryData<string, string> Facets
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var facet in new[] { "collation", "charset", "unsigned", "precision" })
                {
                    cases.Add(target.Alias, facet);
                }
            }

            return cases;
        }
    }

    /// <summary>Closes either the actual held table owner or its native frame.</summary>
    public static TheoryData<string, string> Lifetimes
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { "witness", "range", "rollback" })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses both genuine loan kinds as an adversarial input to the opposite protected-read entry.</summary>
    public static TheoryData<string, bool> LoanKinds
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Keeps each failed reservation or cancellation owned by the actual execution.</summary>
    public static TheoryData<string, bool> Limits => LoanKinds;

    /// <summary>Certifies only copied fields and permits a derived inverse without another catalog query.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadSourceAsync_PrivateCopiedFieldRelation_UsesFreshNativeDomainsAndExistingHeldRanges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var code = owner.Metadata.FindProperty(nameof(DomainOwner.Code))!;
        var (coordinate, use) = Copied(binding, code);
        var stored = binding.Address[coordinate];
        using var sourceRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var observation = database.Probe.Observe();
        bool current;

        // Act
        using (var source = await ReadSourceAsync(frame, definition, owner, sourceRange, [code], cancellationToken))
        using (var targetColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [stored],
            cancellationToken))
        using (var relation = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(
            frame,
            definition,
            binding,
            coordinate,
            use,
            source,
            targetColumns))
        using (var inverse = relation.Reverse())
        {
            relation.RequireCurrent(frame, code, stored);
            inverse.RequireCurrent(frame, stored, code);
            current = ReferenceEquals(relation.Origin, code)
                && ReferenceEquals(relation.Destination, stored)
                && !relation.DestinationNullable
                && ReferenceEquals(inverse.Destination, code);
        }

        // WHY: Release sourceRange and privateRange before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        sourceRange.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        privateRange.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(current);
        Assert.Equal(2, database.Probe.Commands.Count(command => IsColumns(command.Sql)));
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Distinguishes a declared FK comparison from private copied-column identity.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadSourceAsync_PrincipalPrivateRelation_AllowsVerifiedFkLengthDifferenceWithoutNativeIoPerUse(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureForeign,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(ForeignDomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 512 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(DomainEdge));
        var principal = definition.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(DomainNode));
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var coordinate = binding
            .Origins
            .ToList()
            .FindIndex(item => item.Uses.Any(origin =>
                origin is GraphPrivateProofSchema.ForeignKeyOrigin { Dependent.Name: nameof(DomainEdge.FromCode) }));

        var use = binding
            .Origins[coordinate]
            .Uses
            .ToList()
            .FindIndex(origin =>
                origin is GraphPrivateProofSchema.ForeignKeyOrigin { Dependent.Name: nameof(DomainEdge.FromCode) });

        var projected = GraphPrivateProofSchema.Project(binding, coordinate, use, true);
        var original = projected.Property!;
        var copied = projected.CopiedProperty!;
        var stored = binding.Address[coordinate];
        using var principalRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            principal.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var ownerRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var observation = database.Probe.Observe();
        bool current;

        // Act
        using (var originalColumns = await ReadSourceAsync(
            frame,
            definition,
            principal,
            principalRange,
            [original],
            cancellationToken))
        using (var copiedColumns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            ownerRange,
            [copied],
            cancellationToken))
        using (var privateColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [stored],
            cancellationToken))
        using (var relation = MySqlGraphNativeColumnFacts.Relation.ForReversedPrivateUse(
            frame,
            definition,
            binding,
            coordinate,
            use,
            originalColumns,
            copiedColumns,
            privateColumns))
        {
            relation.RequireCurrent(frame, original, stored);
            current = ReferenceEquals(relation.Destination, stored);
        }

        // WHY: Release principalRange, ownerRange and privateRange before the following parent proof/frame
        // finalization (await frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes
        // the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        principalRange.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        ownerRange.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        privateRange.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphEndpointBindingKind.Direct,
            Assert.IsType<GraphPrivateProofSchema.ForeignKeyOrigin>(projected.Origin)
                .Key.BindingKind);

        Assert.Equal(96, original.GetMaxLength());
        Assert.Equal(32, copied.GetMaxLength());
        Assert.Equal(32, stored.GetMaxLength());
        Assert.True(current);
        Assert.Equal(3, database.Probe.Commands.Count(command => IsColumns(command.Sql)));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects a fresh native declaration mismatch even after the actual table locator was held.</summary>
    [Theory]
    [MemberData(nameof(Facets))]
    public async Task ReadSourceAsync_ProtectedColumnRead_RejectsActualNativeFacetDrift(
        string target,
        string facet
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var column = facet switch
        {
            "unsigned" => nameof(DomainOwner.Number),
            "precision" => nameof(DomainOwner.Amount),
            _ => nameof(DomainOwner.Text),
        };

        var type = facet switch
        {
            "unsigned" => "int unsigned NOT NULL",
            "precision" => "decimal(10,3) NOT NULL",
            "charset" => "varchar(64) CHARACTER SET latin1 COLLATE latin1_swedish_ci NOT NULL",
            _ => "varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL",
        };

        await context.Database.OpenConnectionAsync(cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(DomainOwner))!;
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(metadata, helper);
        var descriptor = GraphModelMapping.Get(context.Model, typeof(DomainGraph));
        var privateMetadata = GraphPrivateProofSchema.Bind(descriptor, descriptor.Sources.Single())
            .Source.Metadata;

        var privateTable = new MySqlGraphMutationTable(privateMetadata, helper);
        var foreignKeys = privateMetadata
            .GetForeignKeys()
            .Where(foreign => foreign.PrincipalEntityType == metadata
                && foreign.PrincipalKey.Properties.Contains(table.Property(column)))
            .ToArray();

        Assert.NotEmpty(foreignKeys);

        // WHY: This test deliberately changes a referenced source facet, so remove only its generated
        // private FK before installing the drift that the subsequent fresh column read must reject.
        foreach (var foreign in foreignKeys)
        {
            var name = foreign.GetConstraintName(privateTable.Store, table.Store)
                ?? throw new InvalidOperationException("The generated private FK has no native constraint name.");

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{privateTable.Address}} DROP FOREIGN KEY {{helper.DelimitIdentifier(name)}}
                """,
                cancellationToken);
        }

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""ALTER TABLE {{table.Address}} MODIFY {{table.Column(table.Property(column))}} {{type}}""",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var property = owner.Metadata.FindProperty(column)!;
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var observation = database.Probe.Observe();
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var columns = await ReadSourceAsync(frame, definition, owner, range, [property], cancellationToken);
            published = true;
        });

        // WHY: Release range before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The drifted domain qualified."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Single(database.Probe.Commands, command => IsColumns(command.Sql));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Never lets an undisposed token survive its actual range, witness or rollback lifetime.</summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Dispose_PrivateDomainWitness_RevokesOnItsActualOwnerLifetime(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, definition.Descriptor.Sources.Single());
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var columns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            range,
            binding.Address,
            cancellationToken);

        // Act
        if (mode is "witness")
        {
            // WHY: Columns is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            columns.Dispose();
        }
        else if (mode is "range")
        {
            // WHY: Range is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            range.Dispose();
        }
        else
        {
            await frame.CompensateAsync(
                new InvalidOperationException("actual domain witness rollback"),
                cancellationToken);
        }

        // WHY: The test intentionally submits an expired witness to verify rejection before any native dispatch.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => columns.RequireCurrent(

            // WHY: The synchronous rejection check finishes before the outer frame's final disposal.
            // ReSharper disable once AccessToDisposedClosure
            frame));

        // WHY: Columns and range is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();

        if (mode is not "rollback")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // Assert
        Assert.NotNull(failure);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>An authentic source scalar loan cannot qualify a private range, or vice versa.</summary>
    [Theory]
    [MemberData(nameof(LoanKinds))]
    public async Task BeginNativeScalarObservation_ProtectedRead_RejectsTheWrongGenuineObservationKindBeforeCatalogIo(
        string target,
        bool privateRead
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var metadata = privateRead
            ? binding.Source.Metadata
            : owner.Metadata;

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var observation = database.Probe.Observe();
        Exception? failure;

        // Act
        using (var loan = privateRead
            ? frame.BeginNativeScalarObservation(cancellationToken)
            : frame.BeginNativeMetadataObservation(range, metadata, cancellationToken))
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var columns = privateRead
                    ? await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                        frame,
                        loan,
                        definition,
                        binding,
                        range,
                        [binding.Address[0]],
                        cancellationToken)
                    : await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                        frame,
                        loan,
                        definition,
                        owner,
                        range.RequireLocator(frame, metadata),
                        [owner.Metadata.FindProperty(nameof(DomainOwner.Code))!],
                        cancellationToken);
            });
        }

        // WHY: Release range before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The wrong loan qualified."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(database.Probe.Commands, command => IsColumns(command.Sql));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>A matching CLR type cannot replace the canonical schema use's actual observed property.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadSourceAsync_ProtectedDomain_DoesNotAuthorizeAnotherSameClrProperty(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var code = owner.Metadata.FindProperty(nameof(DomainOwner.Code))!;
        var text = owner.Metadata.FindProperty(nameof(DomainOwner.Text))!;
        var (coordinate, use) = Copied(binding, code);
        using var sourceRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        Exception? failure;

        // Act
        using (var source = await ReadSourceAsync(frame, definition, owner, sourceRange, [text], cancellationToken))
        using (var targetColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [binding.Address[coordinate]],
            cancellationToken))
        {
            failure = Record.Exception(() =>
            {
                using var relation = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(

                    // WHY: Record.Exception completes this relation check before the frame and both column witnesses
                    // are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    frame,
                    definition,
                    binding,
                    coordinate,
                    use,

                    // WHY: Record.Exception completes this relation check before the frame and both column witnesses
                    // are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    source,

                    // WHY: Record.Exception completes this relation check before the frame and both column witnesses
                    // are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    targetColumns);
            });
        }

        // WHY: Release sourceRange and privateRange before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        sourceRange.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        privateRange.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The raw alias qualified."),
            cancellationToken);

        // Assert
        Assert.Equal(code.ClrType, text.ClrType);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>A genuine native witness remains tied to the exact frame that observed its columns.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RequireCurrent_ProtectedColumnWitness_RejectsAnotherGenuineNativeFrame(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var otherContext = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var otherDefinition = GraphBinding.Create(otherContext, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherDefinition,
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            range,
            [owner.Metadata.FindProperty(nameof(DomainOwner.Code))!],
            cancellationToken);

        // Act
        // WHY: Record.Exception finishes this foreign-frame check before either owner or the column witness is
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => columns.RequireCurrent(

            // ReSharper disable once AccessToDisposedClosure
            otherFrame));

        // WHY: Release columns and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);
        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Same(otherHost, otherContext.Database.CurrentTransaction);
    }

    /// <summary>Preserves budget and cancellation origin without publishing facts or reading the catalog.</summary>
    [Theory]
    [MemberData(nameof(Limits))]
    public async Task BeginNativeScalarObservation_ProtectedColumnFailure_PreservesBudgetOrCallerCancellationOrigin(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cancel
                    ? 64
                    : 3,
            },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var observation = database.Probe.Observe();
        Exception? failure;

        // Act
        using (var loan = frame.BeginNativeScalarObservation(cancellationToken))
        {
            if (cancel)
            {
                await demand.CancelAsync();
            }

            failure = await Record.ExceptionAsync(async () =>
            {
                using var columns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                    frame,
                    loan,
                    definition,
                    owner,
                    range.RequireLocator(frame, owner.Metadata),
                    [
                        owner.Metadata.FindProperty(nameof(DomainOwner.Text))!,
                        owner.Metadata.FindProperty(nameof(DomainOwner.Number))!,
                    ],
                    demand.Token);
            });
        }

        // WHY: Release range before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The bounded read qualified."),
            cancellationToken);

        // Assert
        if (cancel)
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.True(execution.IsOwnedBudgetFailure(Assert.IsType<GraphBudgetExceededException>(failure)));
        }

        Assert.DoesNotContain(database.Probe.Commands, command => IsColumns(command.Sql));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Detaches the original exact property selection before genuine catalog callbacks execute.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadSourceAsync_ProtectedColumnSelection_DoesNotFollowCallerArrayMutationDuringNativeRead(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var callback = new SelectionMutation();
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var code = owner.Metadata.FindProperty(nameof(DomainOwner.Code))!;
        var text = owner.Metadata.FindProperty(nameof(DomainOwner.Text))!;
        var (coordinate, use) = Copied(binding, code);
        IProperty[] selected = [code];
        using var sourceRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        callback.Selected = selected;
        callback.Replacement = text;
        bool current;

        // Act
        using (var source = await ReadSourceAsync(frame, definition, owner, sourceRange, selected, cancellationToken))
        using (var targetColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [binding.Address[coordinate]],
            cancellationToken))
        using (var relation = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(
            frame,
            definition,
            binding,
            coordinate,
            use,
            source,
            targetColumns))
        {
            relation.RequireCurrent(frame, code, binding.Address[coordinate]);
            current = true;
        }

        // WHY: Release sourceRange and privateRange before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        sourceRange.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        privateRange.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(callback.NativeCommand);
        Assert.Same(text, selected[0]);
        Assert.True(current);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    private static bool IsColumns(
        string sql
    ) => sql.Contains(
        "INNER JOIN information_schema.COLUMNS AS c",
        StringComparison.Ordinal);

    private static (int Coordinate, int Use) Copied(
        GraphPrivateProofSchema.Binding binding,
        IProperty property
    )
    {
        for (var coordinate = 0; coordinate < binding.Origins.Count; coordinate++)
        {
            var use = binding
                .Origins[coordinate]
                .Uses
                .ToList()
                .FindIndex(origin =>
                    origin is GraphPrivateProofSchema.OwnerPropertyOrigin copied
                    && ReferenceEquals(copied.Property, property));

            if (use >= 0)
            {
                return (coordinate, use);
            }
        }

        throw new InvalidOperationException("The actual copied private coordinate is absent.");
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadSourceAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphSourceDescriptor source,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                source,
                range.RequireLocator(frame, source.Metadata),
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadPrivateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeMetadataObservation(
            range,
            binding.Source.Metadata,
            cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                binding,
                range,
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<DomainOwner>()
            .ToTable("ColumnDomainOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainOwner>()
            .Property(row => row.Code)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<DomainOwner>()
            .Property(row => row.Text)
            .HasMaxLength(64)
            .IsRequired()
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<DomainOwner>()
            .Property(row => row.Amount)
            .HasPrecision(9, 2);

        var key = GraphKey.Components(
            (DomainKey value) => new
            {
                value.Code,
                value.Text,
                value.Number,
                value.Amount,
            },
            parts => new DomainKey(parts.Code, parts.Text, parts.Number, parts.Amount));

        model.HasGraph<DomainGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<DomainOwner>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Code,
                        row.Text,
                        row.Number,
                        row.Amount,
                    })
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ColumnDomainPrivate")));
        });
    }

    private static void ConfigureForeign(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<DomainNode>()
            .ToTable("ColumnDomainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainNode>()
            .Property(row => row.Code)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<DomainEdge>()
            .ToTable("ColumnDomainEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainEdge>()
            .Property(row => row.FromCode)
            .HasMaxLength(32)
            .IsRequired();

        model
            .Entity<DomainEdge>()
            .Property(row => row.ToCode)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<DomainEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromCode)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<DomainEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToCode)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<ForeignDomainGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<DomainNode>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<DomainEdge>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ColumnDomainForeignPrivate")));
        });
    }

    private sealed class SelectionMutation : DbCommandInterceptor
    {
        internal IProperty[]? Selected { get; set; }
        internal IProperty? Replacement { get; set; }
        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Selected is { } selected
                && Replacement is { } replacement
                && IsColumns(command.CommandText))
            {
                Calls++;
                NativeCommand = command is MySqlCommand;
                selected[0] = replacement;
                Selected = null;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Supplies one copied private proof address.</summary>
    public sealed class DomainGraph : GraphAccess<long, DomainKey>;

    /// <summary>Declares every observed drift field as an actual canonical coordinate.</summary>
    public readonly record struct DomainKey(
        string Code,
        string Text,
        int Number,
        decimal Amount
    );

    /// <summary>Supplies actual FK-backed simple endpoint addresses.</summary>
    public sealed class ForeignDomainGraph : GraphAccess<long, string>;

    /// <summary>Supplies source columns with independently installed native facets.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainOwner
    {
        /// <summary>Gets or sets the mapped Id value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the mapped Code value.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped Text value.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped Number value.</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets the mapped Amount value.</summary>
        public decimal Amount { get; set; }
    }

    /// <summary>Supplies a wider actual principal domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainNode
    {
        /// <summary>Gets or sets the mapped Id value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the mapped Code value.</summary>
        public string Code { get; set; } = string.Empty;
    }

    /// <summary>Supplies the declared narrow/wide FK correspondence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainEdge
    {
        /// <summary>Gets or sets the mapped Id value.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the mapped FromCode value.</summary>
        public string FromCode { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped ToCode value.</summary>
        public string ToCode { get; set; } = string.Empty;

        /// <summary>Gets or sets the mapped From value.</summary>
        public DomainNode From { get; set; } = null!;

        /// <summary>Gets or sets the mapped To value.</summary>
        public DomainNode To { get; set; } = null!;
    }
}
