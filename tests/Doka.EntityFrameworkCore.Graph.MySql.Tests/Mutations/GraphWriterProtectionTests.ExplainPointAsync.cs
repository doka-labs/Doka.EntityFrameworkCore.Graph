namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    private static async Task<List<TraditionalIndexPlan>> ExplainPointAsync(
        WriterReadBasisContext context,
        bool keyOnly,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            {{MySqlExplainFacts.TraditionalPrefix(context)}}{{WriterReadBasisFixture.NodeSql(
                context,
                WriterReadLock.Share,
                keyOnly: keyOnly)}}
            """;

        foreach (var parameter in WriterReadBasisFixture.NodeParameters(
            context,
            7,
            WriterReadBasisFixture.OtherTenantNodeId))
        {
            command.Parameters.Add(parameter);
        }

        context.RecordNative(command, "reader");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var table = reader.GetOrdinal("table");
        var key = reader.GetOrdinal("key");
        var extra = reader.GetOrdinal("Extra");
        List<TraditionalIndexPlan> result = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(
                new TraditionalIndexPlan(
                    reader.IsDBNull(table)
                        ? null
                        : reader.GetString(table),
                    reader.IsDBNull(key)
                        ? null
                        : reader.GetString(key),
                    reader.IsDBNull(extra)
                        ? null
                        : reader.GetString(extra)));
        }

        Assert.False(await reader.NextResultAsync(cancellationToken));

        return result;
    }

    private static bool HasCoveringIndex(
        IReadOnlyList<TraditionalIndexPlan> plan,
        string expected
    )
    {
        // WHY: JSON schema 2 can reduce a const table to rows_fetched_before_execution and omit its index.
        // Explicit tabular EXPLAIN retains the native key and exact Using index covering receipt.
        return plan.Any(row => row.Table == "n"
            && row.Index == expected
            && row
                .Extra
                ?.Split(';', StringSplitOptions.TrimEntries)
                .Contains("Using index", StringComparer.Ordinal) is true);
    }

    private void WriteEvidence(
        string scenario,
        string target,
        WriterSessionFacts before,
        WriterSessionFacts? after,
        WriterLockWaitObservation? wait,
        WriterReadBasisFixture fixture,
        params WriterReadBasisContext[] contexts
    )
    {
        _output.WriteLine(scenario + "; target=" + target);
        _output.WriteLine("before=" + SessionEvidence(before));
        _output.WriteLine(
            "after="
            + (after is null
                ? "not-observed"
                : SessionEvidence(after)));

        _output.WriteLine("native-wait=" + JsonSerializer.Serialize(wait));

        var efCommands = fixture.Probe.Commands;

        // WHY: Read one captured EF command snapshot in its recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < efCommands.Count; commandIndex++)
        {
            var command = efCommands[commandIndex];
            _output.WriteLine("EF " + JsonSerializer.Serialize(command));
        }

        foreach (var context in contexts)
        {
            var nativeCommands = context.NativeCommands;

            // WHY: Read one captured ADO command snapshot for each context in recorded order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var commandIndex = 0; commandIndex < nativeCommands.Count; commandIndex++)
            {
                var command = nativeCommands[commandIndex];
                _output.WriteLine("ADO " + JsonSerializer.Serialize(command));
            }
        }
    }

    private void WriteError(
        string name,
        Exception? error
    ) => _output.WriteLine(
        name
        + "="
        + (error?.ToString() ?? "none")
        + "; nativeCode="
        + (error is MySqlException native
            ? native.Number.ToString(CultureInfo.InvariantCulture)
            : "none")
        + "; sqlState="
        + (error is MySqlException sql
            ? sql.SqlState
            : "none"));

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

    private sealed record TraditionalIndexPlan(
        string? Table,
        string? Index,
        string? Extra
    );
}
