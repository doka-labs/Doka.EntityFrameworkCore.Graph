namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    private void WriteEvidence(
        string scenario,
        string target,
        string requestedProfile,
        WriterSessionFacts before,
        WriterSessionFacts after,
        WriterReadRow? old,
        WriterReadRow? observed,
        WriterReadRow? oracle,
        string? ownSentinel,
        string? externalSentinel,
        Exception? primary,
        Exception? cleanup,
        IReadOnlyList<NativeCommandObservation> efCommands,
        NativeCommandObservation[] nativeCommands
    )
    {
        _output.WriteLine(scenario + "; target=" + target + "; requestedProfile=" + requestedProfile);
        _output.WriteLine("before=" + SessionEvidence(before));
        _output.WriteLine("after=" + SessionEvidence(after));
        _output.WriteLine(
            "old="
            + JsonSerializer.Serialize(old)
            + "; observed="
            + JsonSerializer.Serialize(observed)
            + "; committedOracle="
            + JsonSerializer.Serialize(oracle));

        _output.WriteLine(
            "sentinelHost="
            + (ownSentinel ?? "not-sampled")
            + "; sentinelCommitted="
            + (externalSentinel ?? "absent"));

        _output.WriteLine(
            "primary="
            + (primary?.ToString() ?? "none")
            + "; nativeCode="
            + (primary is MySqlException native
                ? native.Number.ToString(CultureInfo.InvariantCulture)
                : "none")
            + "; sqlState="
            + (primary is MySqlException sql
                ? sql.SqlState
                : "none"));

        _output.WriteLine("cleanup=" + (cleanup?.ToString() ?? "none"));

        // WHY: Report the supplied EF command snapshot in its recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < efCommands.Count; commandIndex++)
        {
            var command = efCommands[commandIndex];
            _output.WriteLine("EF " + JsonSerializer.Serialize(command));
        }

        foreach (var command in nativeCommands)
        {
            _output.WriteLine("ADO " + JsonSerializer.Serialize(command));
        }
    }

    private static string SessionEvidence(
        WriterSessionFacts facts
    ) => JsonSerializer.Serialize(
        new
        {
            facts.Version,
            facts.SessionIsolation,
            facts.Autocommit,
            facts.SnapshotIsolation,
            facts.OptimizerSwitch,
            facts.InTransaction,
            facts.ConnectionId,
            facts.ContextRental,
            facts.TransactionId,
            facts.TrackedEntries,
        });
}
