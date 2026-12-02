namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
    internal override async ValueTask<long?> TryPopulateAdjacencyAsync(
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var plan = SetPopulation();

        if (plan is null
            || !_owner._databaseImageMode
            || !_owner._databaseImagesReady)
        {
            return null;
        }

        if (!await PopulationStructureAsync(plan, cancellationToken)
            .ConfigureAwait(false))
        {
            // WHY: The detailed reference reports invalid source data with its existing exact reason.
            return null;
        }

        var count = await PopulationCountAsync(plan, cancellationToken)
            .ConfigureAwait(false);

        GraphAdjacencyTableRole[] roles = [GraphAdjacencyTableRole.MultiOwner, GraphAdjacencyTableRole.MultiArc];

        foreach (var role in roles)
        {
            var metadata = plan.Metadata(role);
            var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
            var table = Table(source);
            var command = Lease.CreateCommand(string.Empty, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            var scope = table.Bind(command, metadata.FindProperty("S0")!, GraphKey.UntypedValue);
            var target = table.Bind(command, metadata.FindProperty("Generation")!, generation);
            command.CommandText = plan.InsertSql(role, scope, target);
            await PopulationEffectAsync(command, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!await ValidateSetPopulationAsync(plan, generation, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invariant("The native set population did not preserve its complete source and endpoint witnesses.");
        }

        UnverifiedDispatch = false;

        return checked(count * 2);
    }

    internal override async ValueTask<bool> TryValidateAdjacencyPopulationAsync(
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var plan = SetPopulation();

        return plan is not null
            && await ValidateSetPopulationAsync(plan, generation, cancellationToken)
                .ConfigureAwait(false);
    }

    internal override async ValueTask<bool> TryValidateAdjacencyStructureAsync(
        CancellationToken cancellationToken
    )
    {
        var plan = SetPopulation();

        return plan is not null
            && await PopulationStructureAsync(plan, cancellationToken)
                .ConfigureAwait(false);
    }

    internal override async ValueTask<bool> TryClearAdjacencyAsync(
        CancellationToken cancellationToken
    )
    {
        var plan = SetPopulation();

        if (plan is null
            || !_owner._databaseImageMode
            || !_owner._databaseImagesReady)
        {
            return false;
        }

        GraphAdjacencyTableRole[] roles = [GraphAdjacencyTableRole.MultiArc, GraphAdjacencyTableRole.MultiOwner];

        foreach (var role in roles)
        {
            var metadata = plan.Metadata(role);
            var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
            var table = Table(source);
            var command = Lease.CreateCommand(string.Empty, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            var predicate = table.Match(command, GraphRelationalAdjacencyState.Scope(this, source));
            command.CommandText = $$"""DELETE FROM {{table.Address}} WHERE {{predicate}}""";
            await PopulationEffectAsync(command, cancellationToken)
                .ConfigureAwait(false);

            command.CommandText = $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{predicate}}""";

            if (Convert.ToInt64(
                    await command
                        .ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture)
                != 0)
            {
                throw Invariant("The protected set deletion left a private population row behind.");
            }

            Validate(cancellationToken);
        }

        UnverifiedDispatch = false;

        return true;
    }

    private GraphAdjacencySetPopulation? SetPopulation()
    {
        // WHY: A finite work budget must preserve per-examined-row admission before execution.
        // The ordinary bounded reference owns that contract; this whole-set plan requires no work cap.
        return Execution.RemainingTransitions is not null
            ? null
            : GraphAdjacencySetPopulation.TryCreate(
                Binding.Descriptor,
                Binding.Context.GetService<ISqlGenerationHelper>());
    }

    private async ValueTask<bool> ValidateSetPopulationAsync(
        GraphAdjacencySetPopulation plan,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        if (!await PopulationStructureAsync(plan, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        foreach (var role in new[] { GraphAdjacencyTableRole.MultiOwner, GraphAdjacencyTableRole.MultiArc })
        {
            var metadata = plan.Metadata(role);
            var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
            var table = Table(source);
            var command = Lease.CreateCommand(string.Empty, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            var scope = table.Bind(command, metadata.FindProperty("S0")!, GraphKey.UntypedValue);
            var target = table.Bind(command, metadata.FindProperty("Generation")!, generation);
            command.CommandText = plan.ExactSql(role, scope, target);

            if (Convert.ToInt64(
                    await command
                        .ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture)
                != 1)
            {
                Validate(cancellationToken);

                return false;
            }

            Validate(cancellationToken);
        }

        return true;
    }

    private async ValueTask<bool> PopulationStructureAsync(
        GraphAdjacencySetPopulation plan,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var table = Table(plan.OriginalSource);
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var scope = table.Bind(command, plan.OriginalSource.GraphKey!.Properties[0].Metadata, GraphKey.UntypedValue);
        command.CommandText = plan.StructureSql(scope);
        var valid = Convert.ToInt64(
                await command
                    .ExecuteScalarAsync(cancellationToken)
                    .ConfigureAwait(false),
                CultureInfo.InvariantCulture)
            == 1;

        Validate(cancellationToken);

        return valid;
    }

    private async ValueTask<long> PopulationCountAsync(
        GraphAdjacencySetPopulation plan,
        CancellationToken cancellationToken
    )
    {
        var table = Table(plan.OriginalSource);
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var scope = table.Bind(command, plan.OriginalSource.GraphKey!.Properties[0].Metadata, GraphKey.UntypedValue);
        command.CommandText = plan.CountSql(scope);
        var count = Convert.ToInt64(
            await command
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false),
            CultureInfo.InvariantCulture);

        Validate(cancellationToken);

        return count;
    }

    private async Task PopulationEffectAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        RequireProtection();
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        UnverifiedDispatch = true;

        // WHY: Complete native before-images cover set effects without a growing client row journal.
        // Affected counts are not publication evidence; the exact anti-join check follows population.
        _ = await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);
    }
}
