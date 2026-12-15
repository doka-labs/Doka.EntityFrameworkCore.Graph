namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Retains separate definitions on one real frame while preserving the original Local binding.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BindHostDefinitions_FiniteDefinitionEnvelope_ReusesSubsetsWithoutChangingThePrimaryBinding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var primary = GraphBinding.Create(context, typeof(HostGraph));
        var secondary = GraphBinding.Create(context, typeof(OtherHostGraph));
        var execution = new GraphExecutionScope(primary.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(primary, execution, facts, cancellationToken);

        // Act
        scope.BindHostDefinitions([primary, secondary]);
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(primary), Request(secondary)],
            cancellationToken);

        scope.BindHostDefinitions([secondary]);
        scope.RequireHostBinding(primary);
        scope.RequireHostBinding(secondary);
        var versions = protection
            .Witnesses
            .Select(witness => witness.CurrentVersion)
            .ToArray();

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Same(primary, scope.Binding);
        Assert.Equal([0L, 0L], versions);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerReleased);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects widening, equivalent replacements, foreign contexts and capture after effects.</summary>
    [Theory]
    [MemberData(nameof(EnvelopeCases))]
    public async Task BindHostDefinitions_DefinitionEnvelope_RejectsUnadmittedBindingsAndLateCapture(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var foreign = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var primary = GraphBinding.Create(context, typeof(HostGraph));
        var secondary = GraphBinding.Create(context, typeof(OtherHostGraph));
        var replacement = GraphBinding.Create(context, typeof(HostGraph));
        var other = GraphBinding.Create(foreign, typeof(HostGraph));
        var execution = new GraphExecutionScope(primary.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(primary, execution, facts, cancellationToken);
        var callerOwned = new[] { primary };
        var effectBoundaryRows = 0;

        if (scenario is "after-effect")
        {
            // WHY: Reach the envelope's late-capture guard after a genuine native protection
            // read. An unqualified effect is rejected earlier by the shared marker boundary.
            var metadata = context.Model.FindEntityType(typeof(Owner))
                ?? throw new InvalidOperationException("The actual Host proof-owner model is absent.");

            var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
            var values = new Dictionary<IProperty, object?> { [table.Property(nameof(Owner.Id))] = 7L };
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                null,
                values,
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            while (await read.Reader.ReadAsync(cancellationToken))
            {
                effectBoundaryRows++;
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        }

        // Act
        var failure = Record.Exception(() =>
        {
            switch (scenario)
            {
                case "widen":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions([primary, secondary]);
                    break;
                case "replacement":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.RequireHostBinding(replacement);
                    break;
                case "foreign-context":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions([other]);
                    break;
                case "after-effect":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.Boundary.RecordPossibleEffect();

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);
                    break;
                case "caller-mutation":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);
                    callerOwned[0] = replacement;

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.RequireHostBinding(primary);

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.RequireHostBinding(replacement);
                    break;
                default:
                    throw new ArgumentException("Unknown envelope rejection case.", nameof(scenario));
            }
        });

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Same(primary, scope.Binding);
        Assert.Equal(scenario == "after-effect", facts.EffectsMayHaveDispatched);
        Assert.Equal(
            scenario is "after-effect"
                ? 1
                : 0,
            effectBoundaryRows);

        Assert.Equal(scenario is "after-effect", facts.HasQualifiedRollbackMarker);
        Assert.Empty(facts.CleanupFailures);
    }
}
