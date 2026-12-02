namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    /// <summary>An opaque owner is scanned through genuine preacquired parent chunks in both APIs.</summary>
    [Theory]
    [MemberData(nameof(GlobalAtomicOwners))]
    public async Task Open_GlobalAtomicAuxiliaryReads_KeepBoundedActualParentChunks(
        string target,
        bool queryChunks
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateSimpleDatabaseAsync(target, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SimpleValueGraph));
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
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Window);
        using var observation = database.Probe.Observe();

        // Act
        var count = 0;

        using (var current = features.Open(source))
        {
            if (queryChunks)
            {
                while (await current.MoveNextRootAsync(cancellationToken))
                {
                    var query = current.CurrentQuery();
                    var row = Expression.Parameter(query.ElementType, "globalAtomicWindow");
                    var selected = MySqlGraphSourceQuery.Select<bool>(
                        query,
                        Expression.Lambda(Expression.Constant(true), row));

                    using var rows = await MySqlGraphRows<bool>.ReadAsync(
                        selected,
                        execution,
                        2,
                        lease: frame.Lease,
                        cancellationToken: cancellationToken);

                    count += rows?.Count ?? 0;
                }
            }
            else
            {
                while (true)
                {
                    using var page = await current.ReadAsync(2, cancellationToken);

                    if (page is null)
                    {
                        break;
                    }

                    count += page.Count;
                }
            }
        }

        // WHY: Release configured source and feature views before frame completion and zero
        // retained-state/native-reader checks.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before frame completion and the retained-state and native-reader checks.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
