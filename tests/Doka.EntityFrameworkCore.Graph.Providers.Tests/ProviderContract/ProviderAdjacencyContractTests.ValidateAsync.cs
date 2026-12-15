namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyContractTests
{
    /// <summary>Invalid stored ordinals remain captured Graph corruption rather than indexing failures.</summary>
    [Theory]
    [InlineData("sqlite", false)]
    [InlineData("sqlite", true)]
    [InlineData("sqlite-memory", false)]
    [InlineData("sqlite-memory", true)]
    public async Task ValidateAsync_InvalidStoredOrientation_IsReportedBeforeTupleComparison(
        string target,
        bool validation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var update = InvalidOrientationSql(host);
        Exception? primary = null;

        await host.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON", cancellationToken);

        try
        {
            var updatedRows = await host.Database.ExecuteSqlRawAsync(update, cancellationToken);
            var graph = ProviderSeed
                .Scope(host)
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 100000,
                    });

            GraphValidationReport<long, long, long>? report = null;
            Exception? failure = null;

            // Act
            if (validation)
            {
                report = await graph
                    .Maintenance()
                    .ValidateAsync(
                        new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredDerivedStructures },
                        cancellationToken);
            }
            else
            {
                failure = await Record.ExceptionAsync(() => graph
                    .Mutations()
                    .Edge(11)
                    .RemoveAsync(cancellationToken));
            }

            var retained = await host
                .Edges
                .AsNoTracking()
                .AnyAsync(edge => edge.Id == 11, cancellationToken);

            // Assert
            Assert.Equal(1, updatedRows);
            AssertCorruptionCaptured(validation, report, failure);
            Assert.True(retained);
            Assert.Same(transaction, host.Database.CurrentTransaction);
        }
        catch (Exception failure)
        {
            primary = failure;
        }
        finally
        {
            try
            {
                await host.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF", CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                primary = primary is null
                    ? cleanup
                    : new AggregateException(primary, cleanup);
            }
        }

        if (primary is not null)
        {
            ExceptionDispatchInfo
                .Capture(primary)
                .Throw();
        }
    }

    private static string InvalidOrientationSql(
        ProviderContext host
    )
    {
        var helper = host.GetService<ISqlGenerationHelper>();
        var arc = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ProviderAdjacencyMultiArc");

        return $$"""
            UPDATE {{
                helper.DelimitIdentifier(arc.GetTableName()!, arc.GetSchema())
            }}
            SET {{helper.DelimitIdentifier("Orientation")}} = 2
            WHERE {{helper.DelimitIdentifier("L0")}} = 11
            """;
    }

    private static void AssertCorruptionCaptured(
        bool validation,
        GraphValidationReport<long, long, long>? report,
        Exception? failure
    )
    {
        if (validation)
        {
            var actual = Assert.IsType<GraphValidationReport<long, long, long>>(report);
            Assert.False(actual.IsValid);
            Assert.Contains(
                actual.FindingCounts,
                count => count.Code is GraphValidationCode.DerivedState && count.Count.Value > 0);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.NotNull(GraphFailures.Inspect(failure));
        }
    }

    /// <summary>Inspection remains observational and destructive mutations retain missing-coverage evidence.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ValidateAsync_MissingDerivedArc_IsReportedAndRejectedBeforeOriginalDeletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await RemoveArcAsync(host, 11, cancellationToken);

        // Act
        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.ConfiguredDerivedStructures,
                    MaximumFindings = 0,
                },
                cancellationToken);

        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Edge(11)
            .RemoveAsync(cancellationToken));

        var original = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var remaining = await CountArcsAsync(host, cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Empty(report.Findings);
        Assert.True(report.FindingsTruncated);
        Assert.True(report.TotalFindingCount.Value > 0);
        Assert.Contains(
            report.FindingCounts,
            count => count.Code is GraphValidationCode.DerivedState && count.Count.Value > 0);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(11L, original.Id);
        Assert.Equal(0L, remaining);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
