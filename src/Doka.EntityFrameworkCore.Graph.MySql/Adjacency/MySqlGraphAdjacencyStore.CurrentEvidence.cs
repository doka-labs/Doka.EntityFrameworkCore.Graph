namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphAdjacencyStore
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Correlates anomalous candidate effects through the existing complete current-source scalar
    /// proof.</summary>
    private static async ValueTask<GraphAdjacencyContributionEvidence> ReadCurrentContributionAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        GraphArcSet arcs,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var frame = protection.Frame;
        var inputs = page.NativeInputs(row);
        RelationalDataReader? reader = null;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        Exception? failure = null;
        var reserved = false;
        var evidence = default(GraphAdjacencyContributionEvidence);

        try
        {
            page.RequireRow(scope, row);
            processing = frame.BeginNativeScalarObservation(cancellationToken);
            List<MySqlGraphParameter> parameters = [];
            var sql = BindOriginalInspectionSql(
                scope,
                generation,
                page,
                row,
                0,
                parameters,
                processing.Value);

            frame.Execution.Retain(1);
            reserved = true;
            var actual = await MySqlGraphCommand
                .ReadProtectionAsync(frame.Lease, frame.Execution, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw Invariant("The candidate contribution proof has no genuine native scalar owner.");

            inputs.RequireCurrent(frame, protection.Descriptor);
            processing.Value.RequireScalarCurrent(frame, cancellationToken);

            if (native.FieldCount != 12
                || !await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("The candidate contribution proof lost its complete current-source tuple.");
            }

            frame.Execution.AcquireTransition();
            evidence = ContributionEvidence(native, protection, arcs);

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                frame.Execution.AcquireTransition();
                throw Invariant("The candidate contribution proof returned multiple current-source tuples.");
            }

            if (await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The candidate contribution proof returned an unrelated native result set.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, failure);
        }

        failure = ReleaseObservation(protection, inputs, processing, failure);
        GraphReadCleanup.Throw(failure);
        protection.Validate();
        page.RequireRow(scope, row);

        return evidence;
    }

    private static GraphAdjacencyContributionEvidence ContributionEvidence(
        MySqlDataReader native,
        MySqlGraphWriteProtection protection,
        GraphArcSet arcs
    )
    {
        var aggregate = new GraphAdjacencyAggregateEvidence(
            native.GetInt64(4),
            native.GetInt64(5),
            native.GetInt64(6),
            native.GetInt64(7),
            native.GetInt64(8),
            native.GetInt64(9),
            native.GetInt64(10),
            native.GetInt64(11));

        if (native.GetInt32(0) != 0
            || GraphAdjacencyMaintenance.InspectContribution(
                aggregate,
                protection.Descriptor.IsMultigraph,
                arcs.Count) is not GraphAdjacencyContributionDefect.None)
        {
            throw Invariant("An unproved candidate insertion lacks its complete actual native contribution.");
        }

        var evidence = new GraphAdjacencyContributionEvidence(
            true,
            checked((int)aggregate.Orientations),
            (aggregate.FirstOrientation == 1
                ? 1U
                : 0)
            | (aggregate.SecondOrientation == 1
                ? 2U
                : 0));

        _ = GraphAdjacencyMaintenance.RequireContribution(evidence, arcs.Count);

        return evidence;
    }

    private static Exception? ReleaseObservation(
        MySqlGraphWriteProtection protection,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        MySqlGraphMutationScope.NativeObservation? processing,
        Exception? failure
    )
    {
        var frame = protection.Frame;

        if (processing is { } observation)
        {
            try
            {
                inputs.RequireCurrent(frame, protection.Descriptor);
                observation.RequireScalarCurrent(frame, CancellationToken.None);
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, secondary);
            }

            try
            {
                observation.Dispose();
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, secondary);
            }
        }

        return failure;
    }
}
