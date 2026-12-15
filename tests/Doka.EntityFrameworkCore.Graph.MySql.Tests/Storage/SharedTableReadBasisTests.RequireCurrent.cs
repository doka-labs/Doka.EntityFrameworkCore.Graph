namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Equal native tables cannot substitute another graph source or a disposed native page.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task RequireCurrent_ActualSourceAndPageOwnership_SurviveTableAliasing(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var alias = GraphBinding.Create(context, typeof(AliasGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var aliasSource = alias.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(
            [
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    Assert.Single(binding.Descriptor.HostReadProofs),
                    GraphInstanceKey.Of(7L),
                    []),
            ],
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            guard,
            cancellationToken);

        using var current = scope.OpenSource(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine shared source page is absent.");

        var native = page.NativePage;
        await page.EnsureNativeRelationAsync(cancellationToken);
        using var direct = MySqlGraphDirectQuery.Create(
            frame,
            binding.Descriptor,
            source,
            page.NativeRelation.Query,
            MySqlGraphSourceQuery.Locator(source),
            1);

        var facts = await frame.GetRuntimeFactsAsync(cancellationToken);
        await using var command = direct.CreateDbCommand(facts.IsMariaDb);

        // Act
        // WHY: Record.Exception completes this check before the captured frame or other live callback owners are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignPage = Record.Exception(() => native.RequireCurrent(frame, aliasSource));

        // WHY: Record.Exception completes this check before the captured frame or other live callback owners are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignRoot = Record.Exception(() => page.Root.ValidateOwner(

            // WHY: Record.Exception reads frame synchronously, before the captured owners are disposed.
            // ReSharper disable once AccessToDisposedClosure
            frame,
            aliasSource,
            GraphInstanceKey.Of(7L),

            // WHY: Record.Exception reads the scope protection synchronously, before the captured owners are disposed.
            // ReSharper disable once AccessToDisposedClosure
            scope.Protection));

        // WHY: Close page before reusing the same native command/connection for var disposedPage =
        // Record.Exception(() => native.RequireCurrent(frame, source));; delaying closure to lexical scope exit would
        // leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Record.Exception completes this check before the captured frame or other live callback owners are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var disposedPage = Record.Exception(() => native.RequireCurrent(frame, source));

        // WHY: Close current and scope before reusing the same native command/connection for var disposedScope =
        // Record.Exception(() => scope.OpenSource(source));; delaying closure to lexical scope exit would leave a
        // native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The scope is closed before the same native command and connection are reused.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        // WHY: The closed source scope is intentionally accessed to verify that it rejects later source opens.
        // ReSharper disable once AccessToDisposedClosure
        var disposedScope = Record.Exception(() => scope.OpenSource(source));

        // WHY: The explicit release of direct creates the expired/released-owner state tested by the following
        // operation (await CompleteGuardAsync(frame, guard, cancellationToken);); automatic scope cleanup occurs too
        // late.
        // ReSharper disable once DisposeOnUsingVariable
        direct.Dispose();
        await CompleteGuardAsync(frame, guard, cancellationToken);
        command.CommandText = MySqlExplainFacts.LinearJsonText(command.CommandText);
        var json = await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken);
        using var plan = JsonDocument.Parse(json);
        var tables = PlanTables(plan.RootElement)
            .ToArray();

        // Assert
        Assert.NotNull(foreignPage);
        Assert.NotNull(foreignRoot);
        Assert.NotNull(disposedPage);
        Assert.IsType<ObjectDisposedException>(disposedScope);
        Assert.Contains(
            tables,
            table => table.TryGetProperty("key", out var key)
                && key.GetString() == "PRIMARY"
                && table.TryGetProperty("used_key_parts", out var parts)
                && parts
                    .EnumerateArray()
                    .Select(part => part.GetString())
                    .SequenceEqual(["Partition", "Storage"])
                && table.TryGetProperty("access_type", out var access)
                && access.GetString() is "const" or "eq_ref" or "ref" or "range");

        Assert.Contains("LIMIT", command.CommandText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
