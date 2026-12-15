namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeAdmittedStageDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Qualifies copied child fields and the full locator without inventing a lookup tuple.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InstalledObserved_AdmittedAuxiliaryStage_HasRealSourceDomainsAndNoPrincipalIndex(
        string target,
        string kind,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(AdmittedGraph));
        var entityType = kind switch
        {
            "window" => typeof(AdmittedWindow),
            "recurrence" => typeof(AdmittedRule),
            "duration" => typeof(AdmittedDuration),
            "exception" => typeof(AdmittedException),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var source = binding.Descriptor.Sources.Single(item => item.Metadata.ClrType == entityType);
        var role = GraphSourceScope.OwnerRole(source);
        var layout = GraphWorksetDescriptor.AdmittedLayout(binding.Descriptor, source, role);
        Assert.True(GraphSourceScope.RequiresOwnerImage(binding.Descriptor, source));
        Assert.Equal(GraphObservedRelationPurpose.Admitted, layout.Purpose);
        Assert.Same(source, layout.Source);
        Assert.Same(role, layout.OwnerRole);
        Assert.Equal(source.OwnerPath, layout.Parent!.Path);
        Assert.Empty(layout.PrincipalKey);
        Assert.Empty(layout.CanonicalKey);
        Assert.Throws<GraphMappingException>(() => layout.DependentSource);
        Assert.Throws<GraphMappingException>(() => layout.Endpoint);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8192 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        MySqlGraphNativeColumnFacts.ProtectedColumns columns;
        using (var observation = frame.BeginNativeScalarObservation(cancellationToken))
        {
            columns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                frame,
                observation,
                binding,
                source,
                range.RequireLocator(frame, source.Metadata),
                layout
                    .Fields
                    .Select(field => field.Origin)
                    .ToArray(),
                cancellationToken);
        }

        using var protectedColumns = columns;
        MySqlGraphTemporaryWorkspace? workspace = null;
        MySqlGraphInstalledObservedClaim? claim = null;
        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            if (installed)
            {
                var storage = binding.Descriptor.Workset.InstalledObserved(layout);
                Assert.Null(storage.PrincipalIndex);
                Assert.Null(storage.CanonicalIndex);
                Assert.Same(storage.SourceIndex, Assert.Single(storage.Rows.GetIndexes()));
                Assert.False(storage.SourceIndex.IsUnique);
                claim = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
                    frame,
                    binding,
                    storage,
                    Guid.NewGuid(),
                    cancellationToken);

                domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                    frame,
                    binding,
                    layout,
                    columns,
                    claim,
                    cancellationToken);
            }
            else
            {
                workspace = new MySqlGraphTemporaryWorkspace(
                    await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

                domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
                    frame,
                    binding,
                    layout,
                    columns,
                    workspace,
                    "admitted",
                    cancellationToken);
            }

            layout.RequireDefinition(binding.Descriptor);
            domains.RequireCurrent(frame, binding, domains.Table, layout);
            var layoutFields = layout.Fields;

            // WHY: Verify staged native domains in the declared admitted field order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < layoutFields.Count; fieldIndex++)
            {
                var field = layoutFields[fieldIndex];
                var actual = domains.RequireField(frame, binding, domains.Table, layout, field.Origin, field.Carrier);
                var original = columns.RequireSource(frame, binding.Descriptor, source, field.Origin);
                Assert.NotSame(original, actual);
                Assert.True(MySqlGraphNativeColumnFacts.SameRepresentation(original, actual));
                Assert.Equal(original.Nullable, actual.Nullable);
            }

            await RequireNativeIndexesAsync(context, domains.Table.Address, layout, installed, cancellationToken);
        }
        finally
        {
            if (workspace is not null)
            {
                await workspace.CleanupAsync(cancellationToken);
            }

            if (claim is not null)
            {
                await claim.DisposeAsync();
            }

            domains?.Dispose();
        }

        columns.Dispose();

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
