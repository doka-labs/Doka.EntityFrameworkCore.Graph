namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Retains omission separately from explicit null and zero without evaluating getters twice.</summary>
    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task Read_TypedOptionalClaims_KeepPresenceAndEvaluateEachGetterOnce(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        var source = GraphBinding
            .Create(host, typeof(LocalGraph))
            .Descriptor
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var payloadProperty = source.Metadata.FindProperty(nameof(NativeEdge.Payload))
            ?? throw new InvalidOperationException("The fixture payload property is absent.");

        var tenantProperty = source.Metadata.FindProperty(nameof(NativeEdge.TenantId))
            ?? throw new InvalidOperationException("The fixture tenant property is absent.");

        var values = new OptionalValues(mode);
        var input = new GraphMutationValues.Input<OptionalValues>(OptionalData, values);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var claims = input.Read(source, execution);
        var hasPayload = claims.Values.TryGetValue(payloadProperty, out var payload);
        var hasTenant = claims.Values.TryGetValue(tenantProperty, out var tenant);
        var retained = execution.RetainedRecords;
        claims.Dispose();

        // Assert
        Assert.Equal(mode != 0, hasPayload);
        Assert.Equal(mode == 2, hasTenant);
        Assert.Equal(
            mode == 2
                ? "value"
                : null,
            payload);

        Assert.Equal(
            mode == 2
                ? 0L
                : null,
            tenant);

        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.Equal(
            mode switch
            {
                0 => 1L,
                1 => 2L,
                _ => 3L,
            },
            retained);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Preserves an input getter's original failure and releases partial claim accounting.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Read_TypedGetterFailure_KeepsItsIdentityAndReleasesPartialClaims(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        var source = GraphBinding
            .Create(host, typeof(LocalGraph))
            .Descriptor
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var original = new InvalidOperationException("Injected typed input getter failure.");
        var values = new OptionalValues(2) { Failure = original };
        var input = new GraphMutationValues.Input<OptionalValues>(OptionalData, values);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = Record.Exception(() => input.Read(source, execution));

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(0, values.TenantReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
    }

    /// <summary>Rejects explicit null on the actual nonnullable destination without a native effect.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Read_ExplicitNull_DoesNotBecomeOmissionForARequiredDestination(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRequired,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        var source = GraphBinding
            .Create(host, typeof(LocalGraph))
            .Descriptor
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var values = new OptionalValues(1);
        var input = new GraphMutationValues.Input<OptionalValues>(OptionalData, values);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = Record.Exception(() => input.Read(source, execution));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(0, values.TenantReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
    }
}
