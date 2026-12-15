namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>The wire wrapper preserves complete native point access and only bounded derived work.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ReadLinearJsonAsync_WireProjection_KeepsCompletePrimaryPointAccess(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, textLocator: true);
        await using var context = database.CreateContext();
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
        using var observation = database.Probe.Observe();
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine point-plan source row is missing.");

        await PrepareRelationAsync(features, page, cancellationToken);
        using var direct = MySqlGraphDirectQuery.Create(
            frame,
            binding.Descriptor,
            source,
            page.NativeRelation.Query,
            MySqlGraphSourceQuery.Locator(source),
            1);

        var facts = await frame.GetRuntimeFactsAsync(cancellationToken);
        await using var command = direct.CreateDbCommand(facts.IsMariaDb);

        // WHY: Release the producer's page, reader, features and scope before the frame completes and the same native
        // command runs EXPLAIN; the using declarations still release them on a failure path.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: The direct reader is released before the frame completes and the same native command runs EXPLAIN.
        // ReSharper disable once DisposeOnUsingVariable
        direct.Dispose();

        // WHY: The feature view is released before the frame completes and the same native command runs EXPLAIN.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before the frame completes and the same native command runs EXPLAIN.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Act
        // WHY: EXPLAIN owns no Graph evidence and runs after its producer frame has completed.
        // The Host transaction still owns the exact prepared connection, parameters and snapshot.
        var ordinary = command.CommandText;
        command.CommandText = MySqlExplainFacts.LinearJsonText(command.CommandText);
        var json = await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken);
        using var plan = JsonDocument.Parse(json);
        var tables = PlanTables(plan.RootElement)
            .ToArray();

        // Assert
        Assert.Contains(
            tables,
            table => table.TryGetProperty("key", out var key)
                && key.GetString() == "PRIMARY"
                && table.TryGetProperty("used_key_parts", out var parts)
                && parts
                    .EnumerateArray()
                    .Select(part => part.GetString())
                    .SequenceEqual(["Storage"])
                && table.TryGetProperty("access_type", out var access)
                && access.GetString() is "const" or "eq_ref" or "ref" or "range");

        Assert.DoesNotContain(
            tables,
            table => table.TryGetProperty("table_name", out var name)
                && name.GetString() == "p"
                && table.TryGetProperty("access_type", out var access)
                && access.GetString() == "ALL");

        Assert.All(
            tables.Where(table => table.TryGetProperty("table_name", out var name)
                && name
                    .GetString()
                    ?.StartsWith("<derived", StringComparison.Ordinal) is true),
            table => Assert.True(!table.TryGetProperty("rows", out var rows) || rows.GetInt64() <= 2));

        Assert.DoesNotContain("optimizer_switch", ordinary, StringComparison.Ordinal);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
