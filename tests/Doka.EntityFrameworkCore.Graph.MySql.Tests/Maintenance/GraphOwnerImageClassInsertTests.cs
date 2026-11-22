namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Builds the real class statement from native parent rows without inventing a completion receipt.</summary>
public sealed class GraphOwnerImageClassInsertTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphOwnerImageClassInsertTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses the selected qualified dictionary runtime profiles.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Rejects wrong parent lineage and revokes the statement when the borrowed parent page closes.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AcquireAsync_Statement_BorrowsExactPhysicalParentAndRealComparisonNamespace(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => GraphOwnerImageInputTests.Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `InputNodes` (`Id`) VALUES (1),(2)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `InputEdges` (`Id`,`From`,`To`) VALUES (10,1,2)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(GraphOwnerImageInputTests.InputGraph));
        var child = binding.Descriptor.Sources.Single(source => GraphSourceScope.IsAuxiliary(source.Kind));
        var role = GraphSourceScope.OwnerRole(child);
        var parent = GraphSourceScope
            .Resolve(binding.Descriptor, child)[1];

        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var key = role.KeyBinding ?? throw new InvalidOperationException("The actual owner role has no key.");
        var property = key.Components[0].Property!.Metadata;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(
                frame,
                binding,
                cancellationToken));

        using var observation = database.Probe.Observe();

        // Act
        try
        {
            using var parentRange = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                parent.Metadata,
                new Dictionary<IProperty, object?>(),
                cancellationToken);

            using var parents = parentRange.OpenCursor(parent.Metadata.FindPrimaryKey()!.Properties);
            using var page = await parents.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The actual protected parent row is absent.");

            using var childRange = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                child.Metadata,
                new Dictionary<IProperty, object?>(),
                cancellationToken);

            MySqlGraphNativeColumnFacts.ProtectedColumns childColumns;
            using (var loan = frame.BeginNativeScalarObservation(cancellationToken))
            {
                childColumns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                    frame,
                    loan,
                    binding,
                    child,
                    childRange.RequireLocator(frame, child.Metadata),
                    [property],
                    cancellationToken);
            }

            using var columns = childColumns;
            var canonical = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                key.CanonicalType,
                1L,
                2L,
                EdgeKind.Undirected);

            using var input = MySqlGraphOwnerImageInput.Bind(frame, binding, child, role, canonical, cancellationToken);
            using var domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                frame,
                binding,
                input,
                columns,
                workspace,
                "imageclass",
                cancellationToken);

            if (database.Target.IsMariaDb)
            {
                Assert.Equal(MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary, domain.Route(input));
                using var insert = MySqlGraphOwnerImageClassInsert.Create(
                    frame,
                    binding,
                    page,
                    0,
                    input,
                    domain,
                    1,
                    cancellationToken);

                insert.RequireCurrent();
                insert.ParentDependency.RequireCurrent(frame, binding.Descriptor);
                Assert.Same(parent, insert.Parent);
                Assert.Same(child, insert.Source);
                Assert.Same(role, insert.OwnerRole);
                Assert.Equal(1L, insert.Attempt);
                Assert.Contains(domain.Table!.Address, insert.Sql, StringComparison.Ordinal);
                Assert.Contains("RETURNING", insert.Sql, StringComparison.Ordinal);
                Assert.Contains(
                    $$"""AS `{{MySqlGraphOwnerImageClassInsert.ClassAlias}}`""",
                    insert.Sql,
                    StringComparison.Ordinal);

                Assert.Contains(
                    $$"""AS `{{MySqlGraphOwnerImageClassInsert.AttemptAlias}}`""",
                    insert.Sql,
                    StringComparison.Ordinal);

                Assert.Contains(
                    $$"""AS `{{MySqlGraphOwnerImageClassInsert.AgreementAlias}}`""",
                    insert.Sql,
                    StringComparison.Ordinal);

                Assert.Equal(2, insert.Parameters.Count);
                Assert.False(insert.Parameters is MySqlGraphParameter[]);
                Assert.Equal(1L, Assert.IsType<long>(insert.Parameters[0].Value));
                using var foreignRange = await MySqlGraphPhysicalSource.AcquireAsync(
                    frame,
                    node.Metadata,
                    new Dictionary<IProperty, object?>(),
                    cancellationToken);

                using var foreignRows = foreignRange.OpenCursor(node.Metadata.FindPrimaryKey()!.Properties);
                using var foreign = await foreignRows.ReadAsync(1, cancellationToken)
                    ?? throw new InvalidOperationException("The actual foreign source row is absent.");

                var retained = execution.RetainedRecords;
                Assert.Throws<GraphMutationRejectedException>(() => MySqlGraphOwnerImageClassInsert.Create(
                    frame,
                    binding,
                    foreign,
                    0,
                    input,
                    domain,
                    2,
                    cancellationToken));

                Assert.Equal(retained, execution.RetainedRecords);

                // WHY: Release the source page before checking that the derived insert plan refuses access and
                // dispatch.
                // ReSharper disable once DisposeOnUsingVariable
                page.Dispose();
                Assert.Throws<ObjectDisposedException>(insert.RequireCurrent);
                Assert.Throws<ObjectDisposedException>(() => { _ = insert.Sql; });
                Assert.DoesNotContain(
                    database.Probe.Commands,
                    command =>
                        command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
            }
            else
            {
                // WHY: MySQL retains the exact original parameter predicate and has no qualified
                // long-value dictionary/INSERT RETURNING recipe for this research statement.
                Assert.Equal(MySqlGraphNativeColumnFacts.ComparisonRoute.OriginalParameter, domain.Route(input));
                Assert.Null(domain.Table);
                var retained = execution.RetainedRecords;
                var rejection = Assert.Throws<GraphMutationRejectedException>(() =>
                    MySqlGraphOwnerImageClassInsert.Create(
                        frame,
                        binding,
                        page,
                        0,
                        input,
                        domain,
                        1,
                        cancellationToken));

                Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
                Assert.Equal(retained, execution.RetainedRecords);
                Assert.DoesNotContain(
                    database.Probe.Commands,
                    command =>
                        command.Sql.StartsWith("CREATE ", StringComparison.Ordinal)
                        || command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));

                domain.RequireCurrent(frame, binding, child, role);
                page.Range.RequireCurrent(frame);
            }
        }
        finally
        {
            using var cleanup = TestExecutionPolicy.CreateCleanupWatchdog();
            await workspace.CleanupAsync(cleanup.Token);
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
