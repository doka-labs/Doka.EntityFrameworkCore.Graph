namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeColumnDomainTests
{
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

        // WHY: The private range is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            .FindIndex(item => item.Uses.Any(origin => origin is GraphPrivateProofSchema.ForeignKeyOrigin
            {
                Dependent.Name: nameof(DomainEdge.FromCode),
            }));

        var use = binding
            .Origins[coordinate]
            .Uses
            .ToList()
            .FindIndex(origin => origin is GraphPrivateProofSchema.ForeignKeyOrigin
            {
                Dependent.Name: nameof(DomainEdge.FromCode),
            });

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

        // WHY: The owner range is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        ownerRange.Dispose();

        // WHY: The private range is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
}
