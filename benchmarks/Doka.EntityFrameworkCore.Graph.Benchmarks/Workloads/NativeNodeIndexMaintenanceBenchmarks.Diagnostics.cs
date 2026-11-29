namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

public partial class NativeNodeIndexMaintenanceBenchmarks
{
    internal NativeMaintenanceQualification? Qualification { get; private set; }

    private protected override async Task VerifyAsync(
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Nodes);
        var probe = new NativeCommandProbe();
        await PrepareAsync(probe, cancellationToken);
        var previous = GraphExecutionObservationContext.Current;
        var observations = new GraphExecutionObservations(aggregateScopes: true);
        Exception? primaryFailure = null;

        try
        {
            int saved;
            long? driverCommands;

            using (probe.Observe())
            {
                using var driver = Database.IsMySql
                    ? new DriverExecutions()
                    : null;

                try
                {
                    GraphExecutionObservationContext.Current = observations;
                    saved = await SaveAsync(cancellationToken);
                }
                finally
                {
                    GraphExecutionObservationContext.Current = previous;
                }

                driverCommands = driver?.Count;
            }

            var snapshot = observations.CloseAndCapture();
            var commands = probe.Commands.Count;
            var host = _host ?? throw new InvalidOperationException("The qualification Host is absent.");
            var active = await host
                .Set<MaintenanceNode>()
                .AsNoTracking()
                .CountAsync(
                    row => row.Active,
                    cancellationToken);

            if (saved != 1
                || active != Nodes - 1
                || commands == 0
                || !snapshot.IsValid
                || snapshot.ObservedRetained != 0
                || (Database.IsMySql && driverCommands is not > 0))
            {
                foreach (var role in snapshot.Roles)
                {
                    if (role.Current != 0
                        || role.Acquired != role.Released)
                    {
                        Console.WriteLine(
                            $"Role {role.Role}: current={role.Current}, "
                            + $"acquired={role.Acquired}, released={role.Released}");
                    }
                }

                throw new InvalidOperationException(
                    $"""
                    Native index maintenance did not preserve its exact Host ledger:
                    saved={saved}, active={active}, commands={commands}, invalidity={snapshot.Invalidity},
                    remaining={snapshot.ObservedRetained}, acquired={snapshot.Acquired}, released={snapshot.Released}.
                    """);
            }

            if (!IsReference)
            {
                var graph = host
                    .Graph<MaintenanceGraph>()
                    .InGraph(7L);

                using var kd = await graph
                    .KdIndex("spatial")
                    .OpenAsync(cancellationToken);

                using var ordered = await graph
                    .OrderedIndex<long>("ordered")
                    .OpenAsync(cancellationToken);

                if (kd.Count != Nodes - 1
                    || ordered.Count != Nodes - 1
                    || snapshot.ObservedPeak == 0)
                {
                    throw new InvalidOperationException("The real Host save did not update both active indexes.");
                }
            }

            Qualification = new NativeMaintenanceQualification(
                saved,
                active,
                commands,
                driverCommands,
                snapshot.ObservedPeak,
                snapshot.ObservedRetained,
                snapshot.Work(GraphObservationMetric.ExaminedTransitions),
                snapshot.IsValid);

            // WHY: Diagnostic recording runs only during qualification; measured invocations carry no probe/collector.
            Console.WriteLine(
                $"""
                Native maintenance: indexed={!IsReference}, storage={Storage}, nodes={Nodes}, saved={saved}
                Intercepted commands={commands}, peak retained={snapshot.ObservedPeak}
                Remaining retained={snapshot.ObservedRetained}
                MySqlConnector Execute activities={driverCommands?.ToString(CultureInfo.InvariantCulture) ?? "n/a"}
                Observed work={snapshot.Work(GraphObservationMetric.ExaminedTransitions)}
                """);
        }
        catch (Exception primary)
        {
            primaryFailure = primary;
        }

        try
        {
            await CleanupIterationAsync();
        }
        catch (Exception cleanup)
        {
            primaryFailure = primaryFailure is null
                ? cleanup
                : new AggregateException(primaryFailure, cleanup);
        }

        GraphReadCleanup.Throw(primaryFailure);

        // WHY: Release qualification-only command/parameter payloads before any measured iteration.
        // The existing observer reset also confirms that no qualification reader remains open.
        probe
            .Observe()
            .Dispose();

        await using var restored = CreateHost(null);
        var activeAfterRollback = await restored
            .Set<MaintenanceNode>()
            .CountAsync(row => row.Active, cancellationToken);

        var original = await restored
            .Set<MaintenanceNode>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == Nodes / 2 + 1, cancellationToken);

        if (activeAfterRollback != Nodes
            || !original.Active

            // WHY: Cleanup must restore the exact fixture coordinate; a tolerance would hide a partial restore.
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            || original.X != original.Id
            || original.Rank != original.Id)
        {
            throw new InvalidOperationException("Iteration cleanup did not restore the authoritative fixture values.");
        }

        if (!IsReference)
        {
            var definition = GraphModelMapping.Get(restored.Model, typeof(MaintenanceGraph));

            foreach (var entity in definition.NodeIndexes.SelectMany(index => index.StorageEntities(restored.Model)))
            {
                if (await restored
                    .Set<Dictionary<string, object>>(entity.Name)
                    .AnyAsync(cancellationToken))
                {
                    throw new InvalidOperationException("A completed iteration left an archived private generation.");
                }
            }
        }
    }
}

/// <summary>Retains data-only correctness and work evidence outside the measured native operation.</summary>
internal sealed record NativeMaintenanceQualification(
    int SavedRows,
    int ActiveRows,
    int InterceptedCommands,
    long? DriverExecuteActivities,
    long PeakRetained,
    long RemainingRetained,
    long ExaminedWork,
    bool Valid
);
