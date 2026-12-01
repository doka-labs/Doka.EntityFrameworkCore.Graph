namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    /// <summary>A later typed command cannot redirect the raw point while reusing its ordinal.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_TypedProjection_RejectsNativePointParameterRedirection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var redirect = new TypedPointRedirect();
        await using var context = database.CreateContext(interceptor: redirect);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(RawLineageGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine typed-redirection source row is missing.");

        var row = Expression.Parameter(source.Metadata.ClrType, "typedRedirect");
        Expression[] reads =
        [
            GraphRelationalProjection.Property(row, source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!),
        ];

        using (var baseline = await features.ProjectScalarsAsync(page, row, reads, cancellationToken))
        {
            Assert.Equal(11L, baseline[0][0]);
        }

        using var observation = database.Probe.Observe();
        redirect.Armed = true;
        long? observed = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var projected = await features.ProjectScalarsAsync(page, row, reads, cancellationToken);
            observed = (long)projected[0][0]!;
        });

        // WHY: Release source/feature view ownership before completing or compensating the native frame and checking
        // the retained-state ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before the native frame completes or compensates and the ledger is checked.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // Assert
        Assert.Equal(1, redirect.RewrittenCommands);
        Assert.True(
            failure is GraphMutationRejectedException,
            "A redirected typed projection returned "
            + observed?.ToString(CultureInfo.InvariantCulture)
            + " for the original native storage101 page. FailureType="

            // WHY: Build the failure message safely even when the result is null and the type predicate is false.
            // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
            + failure?.GetType()
                .FullName
            + Environment.NewLine
            + (failure?.ToString() ?? "<none>"));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
