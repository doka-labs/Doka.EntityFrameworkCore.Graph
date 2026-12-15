namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Records the actual retained source facts and every native page/relation stage.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task Sum_TextSourceFactLedgerRecordsThe_CompleteAcquisitionAndPageFootprint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;
        var plans = binding
            .Descriptor
            .Sources
            .Select(candidate =>
            {
                var columns = MySqlGraphPhysicalReadBasis.RequiredColumns(binding, candidate);
                var table = StoreObjectIdentifier.Create(candidate.Metadata, StoreObjectType.Table)
                    ?? throw new InvalidOperationException("The actual source plan has no table.");

                return new
                {
                    candidate.Kind,
                    candidate.Path,
                    table.Name,
                    Columns = columns
                        .Select(property => new
                        {
                            property.Name,
                            Column = property.GetColumnName(table),
                        })
                        .ToArray(),
                    Records = columns.Count == 0
                        ? 0
                        : 1 + columns.Count,
                };
            })
            .ToArray();

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        WriteLedgerStage("planned", plans, execution);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            Assert.Equal(6, plans.Sum(plan => plan.Records));
            using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
                frame,
                binding,
                "ALPHA",
                cancellationToken);

            WriteLedgerStage("acquired", plans, execution);
            Assert.Equal(6L, execution.RetainedRecords);
            Assert.Equal(9L, execution.PeakRetainedRecords);
            using var current = maintenance.OpenSource(source);
            using var origin = await current.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine ledger origin is absent.");

            WriteLedgerStage("origin", plans, execution);
            Assert.Equal(9L, execution.RetainedRecords);
            Assert.Equal(9L, execution.PeakRetainedRecords);
            await origin.EnsureNativeRelationAsync(cancellationToken);
            WriteLedgerStage("relation", plans, execution);
            Assert.Equal(12L, execution.RetainedRecords);
            Assert.Equal(12L, execution.PeakRetainedRecords);
            var relation = origin.NativeRelation;
            var participation = SameKeyParticipation(source, key, relation.Query);
            using var dependent = maintenance.OpenFeatureSource(
                source,
                MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
                participation,
                MySqlGraphNativeReadDependency.FromPoints(relation));

            using var page = await dependent.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine dependent ledger page is absent.");

            WriteLedgerStage("dependent", plans, execution);
            Assert.Equal(15L, execution.RetainedRecords);
            Assert.Equal(15L, execution.PeakRetainedRecords);
        });

        WriteLedgerStage("cleanup", plans, execution);
        await frame.CompensateAsync(failure ?? new IOException("The actual ledger completed."), CancellationToken.None);

        WriteLedgerStage("completed", plans, execution);

        // Assert
        Assert.Null(failure);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static LambdaExpression SameKeyParticipation(
        GraphSourceDescriptor source,
        IProperty key,
        IQueryable relation
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "dependent");
        var parent = Expression.Parameter(source.Metadata.ClrType, "origin");
        var equal = GraphRelationalProjection.Equal(
            GraphRelationalProjection.Property(row, key),
            GraphRelationalProjection.Property(parent, key));

        return Expression.Lambda(MySqlGraphSourceQuery.Any(relation, Expression.Lambda(equal, parent)), row);
    }

    private void WriteLedgerStage(
        string stage,
        object plans,
        GraphExecutionScope execution
    ) => _output.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                Stage = stage,
                RequiredColumns = plans,
                Retained = execution.RetainedRecords,
                Peak = execution.PeakRetainedRecords,
            }));
}
