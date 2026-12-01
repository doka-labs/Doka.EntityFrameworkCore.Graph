namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeLongUniqueDictionaryTests
{
    private static MySqlCommand Command(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters
    )
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddRange(
            parameters
                .Select(parameter => new MySqlParameter(
                    parameter.ParameterName,
                    parameter.MySqlDbType) { Value = parameter.Value })
                .ToArray());

        return command;
    }

    private sealed record Input(
        long Sequence,
        object? Value
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Warning(
        string Level,
        int Code,
        string Message
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Admission(
        IReadOnlyList<long> Sequences,
        int RecordsAffected,
        IReadOnlyList<Warning> Warnings,
        long Count
    );
}
