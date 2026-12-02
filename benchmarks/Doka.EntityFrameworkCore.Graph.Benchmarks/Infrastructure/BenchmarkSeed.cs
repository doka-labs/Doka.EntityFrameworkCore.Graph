namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Seeds fixed authoritative fixture values without manufacturing derived coverage.</summary>
internal static class BenchmarkSeed
{
    internal static async Task InsertAsync(
        DbContext host,
        string table,
        (string Column, object Value)[] fields,
        CancellationToken cancellationToken
    )
    {
        var helper = host.GetService<ISqlGenerationHelper>();
        var connection = host.Database.GetDbConnection();

        if (connection.State is not ConnectionState.Open)
        {
            // WHY: The setup context owns this connection until its disposal; fixed seed inserts
            // reuse it without changing the measured operation's connection lifetime.
            await host.Database.OpenConnectionAsync(cancellationToken: cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandTimeout = host.Database.GetCommandTimeout() ?? 0;
        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        var columns = new string[fields.Length];
        var parameters = new string[fields.Length];

        for (var index = 0; index < fields.Length; index++)
        {
            columns[index] = helper.DelimitIdentifier(fields[index].Column);
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@seed" + index.ToString(CultureInfo.InvariantCulture);
            parameter.Value = fields[index].Value;
            command.Parameters.Add(parameter);
            parameters[index] = parameter.ParameterName;
        }

        // WHY: Identifier quoting and actual native parameters have separate owners; no seed
        // value enters executable SQL, including values containing quote or delimiter characters.
        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(table)}} ({{string.Join(",", columns)}})
            VALUES ({{string.Join(",", parameters)}})
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
