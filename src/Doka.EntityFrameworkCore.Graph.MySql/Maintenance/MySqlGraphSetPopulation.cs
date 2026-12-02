namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Executes the shared whole-population plan inside the native maintenance acquisition.</summary>
internal static class MySqlGraphSetPopulation
{
    internal static GraphAdjacencySetPopulation? TryCreate(
        MySqlGraphWriteProtection.MaintenanceScope scope
    )
    {
        var protection = scope.Protection;

        // WHY: Finite examination budgets retain their row-by-row admission contract. Unlimited
        // maintenance can use current locking set reads without exporting any graph rows to the client.
        return protection.Frame.Execution.RemainingTransitions is not null
            ? null
            : GraphAdjacencySetPopulation.TryCreate(
                protection.Descriptor,
                protection.Frame.Lease.Context.GetService<ISqlGenerationHelper>(),
                currentRead: true);
    }

    /// <summary>Populates one owned empty generation through complete native source/witness projections.</summary>
    internal static async ValueTask<bool> TryPopulateAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var plan = TryCreate(scope);

        if (plan is null
            || !await StructureAsync(scope, plan, cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        scope.RequireRebuildGeneration(generation);
        var protection = scope.Protection;
        GraphAdjacencyTableRole[] roles = [GraphAdjacencyTableRole.MultiOwner, GraphAdjacencyTableRole.MultiArc];

        foreach (var role in roles)
        {
            var parameters = Parameters(protection, role, generation);
            protection.BeforeEffect();
            _ = await MySqlGraphCommand
                .ExecuteAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    plan.InsertSql(role, "@population_scope", "@population_generation"),
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            protection.Validate();
        }

        return true;
    }

    /// <summary>Checks source membership and structural rules through actual current locking reads.</summary>
    internal static ValueTask<bool> StructureAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphAdjacencySetPopulation plan,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var property = plan.OriginalSource.GraphKey!.Properties[0].Metadata;
        MySqlGraphParameter[] parameters =
        [
            new(
                "population_scope",
                property.GetRelationalTypeMapping(),
                protection.GraphKey.UntypedValue,
                false),
        ];

        return ScalarAsync(scope, plan.StructureSql("@population_scope"), parameters, cancellationToken);
    }

    /// <summary>Proves each complete role in both directions without relying on affected row counts.</summary>
    internal static async ValueTask<bool> GenerationAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphAdjacencySetPopulation plan,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        protection.GenerationState.RequireGeneration(generation);

        foreach (var role in new[] { GraphAdjacencyTableRole.MultiOwner, GraphAdjacencyTableRole.MultiArc })
        {
            if (!await ScalarAsync(
                    scope,
                    plan.ExactSql(role, "@population_scope", "@population_generation"),
                    Parameters(protection, role, generation),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: A failed fast proof grants no coverage. The existing detailed inspector
                // reports all violations, including finer typed addresses and bounded issue samples.
                return false;
            }
        }

        return true;
    }

    private static MySqlGraphParameter[] Parameters(
        MySqlGraphWriteProtection protection,
        GraphAdjacencyTableRole role,
        ulong generation
    )
    {
        var table = protection.Table(role);

        return
        [
            new MySqlGraphParameter(
                "population_scope",
                table
                    .Property("S0")
                    .GetRelationalTypeMapping(),
                protection.GraphKey.UntypedValue,
                false),
            new MySqlGraphParameter(
                "population_generation",
                table
                    .Property("Generation")
                    .GetRelationalTypeMapping(),
                generation,
                false),
        ];
    }

    private static async ValueTask<bool> ScalarAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var value = false;

        try
        {
            var opened = await MySqlGraphCommand
                .ReadProtectionAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = opened.Reader;
            var native = opened.NativeReader
                ?? throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The complete population proof requires its original native scalar reader.");

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not
            // block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            if (native.FieldCount != 1
                || !await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || native.IsDBNull(0))
            {
                throw GraphRelationalAdjacencyState.Invalid("A complete population proof omitted its scalar result.");
            }

            var scalar = Convert.ToInt64(native.GetValue(0), CultureInfo.InvariantCulture);

            if (scalar is not (0 or 1)
                || await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw GraphRelationalAdjacencyState.Invalid("A complete population proof changed its result layout.");
            }

            value = scalar == 1;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return value;
    }
}
