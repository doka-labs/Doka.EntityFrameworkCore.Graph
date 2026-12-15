namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Selects native diagnostic formats and preserves the inspected session's original configuration.</summary>
internal static class MySqlExplainFacts
{
    /// <summary>Requests actual tabular fields explicitly when MySQL's default may instead be JSON.</summary>
    internal static string TraditionalPrefix(
        DbContext context
    ) => MySqlTestSessionFacts.IsMariaDb(context)
        ? "EXPLAIN "
        : "EXPLAIN FORMAT=TRADITIONAL ";

    /// <summary>Reads genuine native SELECT and table metadata without parsing vendor-rendered SQL literals.</summary>
    internal static async Task<List<SelectPlanRow>> ReadTraditionalSelectPlanAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        Assert.StartsWith("EXPLAIN ", command.CommandText, StringComparison.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var select = reader.GetOrdinal("select_type");
        var table = reader.GetOrdinal("table");
        List<SelectPlanRow> result = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(
                new SelectPlanRow(
                    reader.IsDBNull(select)
                        ? null
                        : reader.GetString(select),
                    reader.IsDBNull(table)
                        ? null
                        : reader.GetString(table)));
        }

        Assert.False(await reader.NextResultAsync(cancellationToken));

        return result;
    }

    /// <summary>Requires a primary SELECT/table receipt rather than a textual plan marker.</summary>
    internal static bool HasNativeSelectPlan(
        IReadOnlyList<SelectPlanRow> rows
    ) => rows.Any(row => row.SelectType is "SIMPLE" or "PRIMARY" && !string.IsNullOrEmpty(row.Table));

    /// <summary>
    /// Explains a Graph wire statement as JSON; MariaDB statement settings stay the outer clause so the plan is the one the
    /// statement actually runs with.
    /// </summary>
    internal static string LinearJsonText(
        string statement
    ) => statement.Insert(SettingsLength(statement), "EXPLAIN FORMAT=JSON ");

    /// <summary>Returns the length of the leading MariaDB statement settings, or zero without any.</summary>
    private static int SettingsLength(
        string statement
    )
    {
        const string end = " FOR ";

        return statement.StartsWith("SET STATEMENT ", StringComparison.Ordinal)
            ? statement.IndexOf(end, StringComparison.Ordinal) + end.Length
            : 0;
    }

    /// <summary>Reads exact legacy index-part metadata and restores the actual session's JSON schema setting.</summary>
    internal static async Task<string> ReadLinearJsonAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        Assert.StartsWith(
            "EXPLAIN FORMAT=JSON ",
            command.CommandText[SettingsLength(command.CommandText)..],
            StringComparison.Ordinal);

        var connection = command.Connection
            ?? throw new InvalidOperationException("The native EXPLAIN command has no actual connection.");

        var original = await ReadJsonVersionAsync(connection, command.Transaction, cancellationToken);
        var restore = original is 2;
        string? json = null;
        Exception? failure = null;

        try
        {
            if (restore)
            {
                // WHY: JSON2 can omit const-table key parts. Schema1 retains the native metadata receipt;
                // this diagnostic must use the existing session because its query can reference temporary tables.
                await SetJsonVersionAsync(connection, command.Transaction, 1, cancellationToken);
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            Assert.Equal(1, reader.FieldCount);
            Assert.True(await reader.ReadAsync(cancellationToken));
            json = reader.GetString(0);
            Assert.False(await reader.ReadAsync(cancellationToken));
            Assert.False(await reader.NextResultAsync(cancellationToken));
        }
        catch (Exception primary)
        {
            failure = primary;
        }
        finally
        {
            if (restore)
            {
                try
                {
                    // WHY: The original value is restored even if cancellation or an uncertain SET interrupted
                    // the diagnostic. No global setting or product session policy is changed.
                    await SetJsonVersionAsync(connection, command.Transaction, 2, CancellationToken.None);
                    Assert.Equal(
                        original,
                        await ReadJsonVersionAsync(connection, command.Transaction, CancellationToken.None));
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }
        }

        GraphReadCleanup.Throw(failure);

        return json ?? throw new InvalidOperationException("The native EXPLAIN returned no JSON plan.");
    }

    private static async Task<int?> ReadJsonVersionAsync(
        DbConnection connection,
        DbTransaction? transaction,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SHOW SESSION VARIABLES LIKE 'explain_json_format_version'";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.Equal(2, reader.FieldCount);

        if (!await reader.ReadAsync(cancellationToken))
        {
            Assert.False(await reader.NextResultAsync(cancellationToken));

            return null;
        }

        Assert.Equal("explain_json_format_version", reader.GetString(0), ignoreCase: true);
        var value = int.Parse(reader.GetString(1), CultureInfo.InvariantCulture);
        Assert.True(value is 1 or 2, "The diagnostic does not recognize this native EXPLAIN JSON schema.");
        Assert.False(await reader.ReadAsync(cancellationToken));
        Assert.False(await reader.NextResultAsync(cancellationToken));

        return value;
    }

    private static async Task SetJsonVersionAsync(
        DbConnection connection,
        DbTransaction? transaction,
        int version,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""
            SET SESSION explain_json_format_version={{version.ToString(CultureInfo.InvariantCulture)}}
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Checks the actual known SELECT-plan root rather than matching property names inside text.</summary>
    internal static bool HasNativeSelectPlan(
        string json
    )
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind is not JsonValueKind.Object)
        {
            return false;
        }

        // WHY: MySQL 9.5+ defaults to JSON schema 2, whose access-path root replaces query_block.
        // https://dev.mysql.com/doc/refman/9.7/en/explain.html
        if (root.TryGetProperty("json_schema_version", out var version))
        {
            return version.ValueKind is JsonValueKind.String
                && version.GetString() == "2.0"
                && !root.TryGetProperty("query_block", out _)
                && root.TryGetProperty("query_type", out var type)
                && type.ValueKind is JsonValueKind.String
                && type.GetString() == "select"
                && root.TryGetProperty("query_plan", out var plan)
                && plan.ValueKind is JsonValueKind.Object
                && plan.TryGetProperty("access_type", out var access)
                && access.ValueKind is JsonValueKind.String
                && !string.IsNullOrEmpty(access.GetString());
        }

        return !root.TryGetProperty("query_plan", out _)
            && root.TryGetProperty("query_block", out var block)
            && block.ValueKind is JsonValueKind.Object
            && block.TryGetProperty("select_id", out var select)
            && select.ValueKind is JsonValueKind.Number
            && select.TryGetInt32(out var id)
            && id > 0;
    }

    /// <summary>Retains only the native SELECT kind and table fields consumed by continuation diagnostics.</summary>
    internal sealed record SelectPlanRow(
        string? SelectType,
        string? Table
    );
}
