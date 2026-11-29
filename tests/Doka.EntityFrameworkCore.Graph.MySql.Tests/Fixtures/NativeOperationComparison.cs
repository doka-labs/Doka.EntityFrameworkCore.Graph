namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Observes native command volume, materialization and logical work for structural comparison tests.</summary>
internal static class NativeOperationComparison
{
    internal static async Task<T> MeasureAsync<T>(
        string name,
        NativeContext context,
        NativeDatabase database,
        List<NativeOperationMeasurement> measurements,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken operationCancellationToken
    )
    {
        var statusBefore = await StatusAsync(context, operationCancellationToken);
        var commandsBefore = database.Probe.Commands.Count;
        var constructions = database.Probe.HostConstructions;
        var materializations = database.Probe.HostMaterializations;
        var compilations = database.Probe.QueryCompilations;
        var result = await operation(operationCancellationToken);
        var statusAfter = await StatusAsync(context, operationCancellationToken);
        var delta = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var pair in statusAfter)
        {
            if (statusBefore.TryGetValue(pair.Key, out var before))
            {
                delta.Add(pair.Key, pair.Value - before);
            }
        }

        var commands = database.Probe.Commands;
        var parameters = 0L;
        var sqlCharacters = 0L;
        var lockingCommands = 0;
        var leadingDmlCommands = 0;

        for (var index = commandsBefore; index < commands.Count; index++)
        {
            var command = commands[index];
            parameters += command.Parameters.Count;
            sqlCharacters += command.Sql.Length;

            if (command.Sql.Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase)
                || command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.OrdinalIgnoreCase))
            {
                lockingCommands++;
            }

            if (command.Sql.StartsWith("INSERT ", StringComparison.OrdinalIgnoreCase)
                || command.Sql.StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase)
                || command.Sql.StartsWith("DELETE ", StringComparison.OrdinalIgnoreCase))
            {
                leadingDmlCommands++;
            }
        }

        // WHY: This is explicitly a command-prefix observation. EF can bundle writes behind
        // session settings; native Com_* counters also distinguish prepared execution. Preserve
        // both raw observations instead of inventing a protocol-independent DML statement total.
        measurements.Add(
            new NativeOperationMeasurement(
                name,
                commands.Count - commandsBefore,
                leadingDmlCommands,
                lockingCommands,
                parameters,
                sqlCharacters,
                database.Probe.HostConstructions - constructions,
                database.Probe.HostMaterializations - materializations,
                delta,
                database.Probe.QueryCompilations - compilations));

        return result;
    }

    private static async Task<IReadOnlyDictionary<string, long>> StatusAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SHOW SESSION STATUS
        WHERE Variable_name IN ('Questions', 'Com_select', 'Com_insert', 'Com_update', 'Com_delete',
        'Com_stmt_execute', 'Com_stmt_prepare', 'Com_stmt_close', 'Com_create_table', 'Com_drop_table',
        'Handler_read_key', 'Handler_read_next', 'Handler_read_rnd_next', 'Created_tmp_tables',
        'Created_tmp_disk_tables', 'Bytes_sent', 'Bytes_received', 'Rows_read', 'Rows_sent')
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0), long.Parse(reader.GetString(1), CultureInfo.InvariantCulture));
        }

        return result;
    }
}

/// <summary>
/// Reports structural command and source-owner work; native counters retain their session boundary.
/// </summary>

// WHY: System.Text.Json reads these properties for the diagnostic report.
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record NativeOperationMeasurement(
    string Name,
    int Commands,
    int CommandsStartingWithDml,
    int LockingCommands,
    long Parameters,
    long SqlCharacters,
    int HostConstructions,
    int HostMaterializations,
    IReadOnlyDictionary<string, long> SessionDelta,
    int QueryCompilations
);
