namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>A returned reader cannot invent a row for false native full-tuple and domain predicates.</summary>
    [Theory]
    [MemberData(nameof(FalseOwnerCases))]
    public async Task ContainsOwnerAsync_HostReader_CannotInventNativeOwnerContainmentOrPhysicalIdentity(
        string target,
        bool contains
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fault = new HiddenOwnerFault("existence");
        await using var context = database.CreateContext(interceptor: fault);
        await SeedAsync(context, true, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        var first = Request(binding)
            .Storage.Version;

        var second = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            binding.Descriptor.HostReadProofs.Single(),
            GraphInstanceKey.Of(8L),
            []).Storage.Version;

        var firstCurrent = await first.ReadCurrentAsync(frame, cancellationToken)
            ?? throw new InvalidOperationException("The first actual native owner must exist.");

        var secondCurrent = await second.ReadCurrentAsync(frame, cancellationToken)
            ?? throw new InvalidOperationException("The second actual native owner must exist.");

        fault.Armed = true;

        // Act
        var matched = contains
            ? await second.ContainsOwnerAsync(frame, firstCurrent.Owner, cancellationToken)
            : await MySqlGraphHostProofStore.SameOwnerAsync(
                frame,
                firstCurrent.Owner,
                secondCurrent.Owner,
                cancellationToken);

        fault.Armed = false;
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var actual = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var actual = await context
            .Set<Owner>()
            .Where(row => row.Id == 7 || row.Id == 8)
            .Select(row => row.RowId)
            .OrderBy(value => value)
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.False(matched);
        Assert.NotNull(fault.Reader);
        Assert.Equal(0, fault.Reader.ManagedReadCalls);
        Assert.Equal(s_expectedLong70L80L, actual);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Null(boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
