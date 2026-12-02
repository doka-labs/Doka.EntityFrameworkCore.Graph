namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Exercises actual principal and dependent roots under both acquisition paths.</summary>
    public static TheoryData<string, bool, bool, bool> Shapes
    {
        get
        {
            var result = new TheoryData<string, bool, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var required in new[] { false, true })
                {
                    foreach (var principal in new[] { false, true })
                    {
                        foreach (var configured in new[] { false, true })
                        {
                            result.Add(target.Alias, required, principal, configured);
                        }
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Executes the same configured public maintenance control for both shared populations.</summary>
    public static TheoryData<string, bool> Populations
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Changes actual native identity or an otherwise implicit presence input.</summary>
    public static TheoryData<string, string> DriftCases => Cases(
        "primary",
        "primary-prefix",
        "presence-width",
        "presence-sign",
        "presence-null",
        "presence-missing",
        "text-collation");

    /// <summary>Interrupts each independently owned source read stage.</summary>
    public static TheoryData<string, string> Failures => Cases("dispatch", "dispose", "converter", "cancel");

    /// <summary>Locks excluded physical rows and a genuinely empty native range.</summary>
    public static TheoryData<string, string> Ranges => Cases("global-hidden", "source-hidden", "presence", "empty");

    /// <summary>Exercises complete dependency coverage and stale ordinary/current predecessors.</summary>
    public static TheoryData<string, string> DependencyCases => Cases("complete", "missing-union", "stale");

    /// <summary>Uses complete native addresses, a collation alias and a foreign graph counter.</summary>
    public static TheoryData<string, string> PointCases => Cases("native-ci", "foreign-graph", "partial");

    /// <summary>
    /// Exercises runtime/generated compact maps for both shared-row populations and native decoys.
    /// </summary>
    public static TheoryData<string, bool, bool, string> CompactOriginalCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var required in new[] { false, true })
                {
                    foreach (var generated in new[] { false, true })
                    {
                        // WHY: Healthy aliases and damaged native witnesses are independent validation inputs.
                        cases.Add(target.Alias, required, generated, "ordinary");
                        cases.Add(target.Alias, required, generated, "decoded-alias");
                        cases.Add(target.Alias, required, generated, "corrupt-witness");
                    }
                }
            }

            return cases;
        }
    }

    private static async ValueTask DropPartitionReferencesAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        List<(string Table, string Constraint)> references = [];

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = """
            SELECT DISTINCT TABLE_NAME, CONSTRAINT_NAME
            FROM information_schema.KEY_COLUMN_USAGE
            WHERE REFERENCED_TABLE_SCHEMA = DATABASE() AND REFERENCED_TABLE_NAME = 'SharedRows' AND
            REFERENCED_COLUMN_NAME = 'Partition'
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                references.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        // WHY: Drop the previously captured foreign keys in their recorded fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var referenceIndex = 0; referenceIndex < references.Count; referenceIndex++)
        {
            var reference = references[referenceIndex];
            var table = $$"""`{{reference.Table.Replace("`", "``", StringComparison.Ordinal)}}`""";
            var constraint = $$"""`{{reference.Constraint.Replace("`", "``", StringComparison.Ordinal)}}`""";
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""ALTER TABLE {{table}} DROP FOREIGN KEY {{constraint}}""";
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async ValueTask CompleteGuardAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        if (guard is not null)
        {
            guard.SealSourceBefore();
            await guard.VerifyUnchangedAsync(cancellationToken);
        }

        await frame.CompleteAsync(cancellationToken);
        guard?.Complete(frame);
        guard?.Dispose();
    }

    private static TheoryData<string, string> Cases(
        params string[] names
    )
    {
        var result = new TheoryData<string, string>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var name in names)
            {
                result.Add(target.Alias, name);
            }
        }

        return result;
    }

    private static IEnumerable<JsonElement> PlanTables(
        JsonElement value
    )
    {
        if (value.ValueKind is JsonValueKind.Object)
        {
            if (value.TryGetProperty("table_name", out _))
            {
                yield return value;
            }

            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var property in value.EnumerateObject())
            {
                foreach (var table in PlanTables(property.Value))
                {
                    yield return table;
                }
            }
        }
        else if (value.ValueKind is JsonValueKind.Array)
        {
            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var item in value.EnumerateArray())
            {
                foreach (var table in PlanTables(item))
                {
                    yield return table;
                }
            }
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        bool required,
        bool principal,
        bool configured,
        CancellationToken cancellationToken,
        bool dependencies = false,
        bool coverDependency = true,
        bool filters = true,
        bool nullablePresence = false,
        bool compactOriginals = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                required,
                principal,
                configured,
                dependencies,
                coverDependency,
                filters,
                nullablePresence,
                compactOriginals),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `SharedOwners` (`Id`,`Version`,`Incarnation`) VALUES (7,'initial',1001),(8,'other',2001)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `SharedNodes` (`Id`,`GraphId`) VALUES (1,7),(2,7),(3,8),(4,8)",
                cancellationToken);

            if (nullablePresence)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRows`
                    (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,
                    `NullablePresence`,`SharedPayload`)
                    VALUES ('ALPHA',101,7,11,1,2,1,1,1,NULL),('ALPHA',102,7,12,1,2,1,1,1,8),
                    ('BETA',101,7,13,1,2,1,1,1,NULL),('ALPHA',104,7,91,1,2,1,0,1,NULL),
                    ('ALPHA',105,7,92,1,2,0,1,1,NULL),('ALPHA',106,8,93,3,4,1,1,1,NULL)
                    """,
                    cancellationToken);
            }
            else
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRows`
                    (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,`Cost`,
                    `PresenceMarker`,`SharedPayload`)
                    VALUES ('ALPHA',101,7,11,1,2,1,1,0,1,NULL),('ALPHA',102,7,12,1,2,1,1,0,1,8),
                    ('BETA',101,7,13,1,2,1,1,0,1,NULL),('ALPHA',104,7,91,1,2,1,0,0,1,NULL),
                    ('ALPHA',105,7,92,1,2,0,1,0,1,NULL),('ALPHA',106,8,93,3,4,1,1,0,1,NULL)
                    """,
                    cancellationToken);
            }

            if (!required)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRows`
                    (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,`SharedPayload`)
                    VALUES ('ALPHA',107,7,94,1,2,1,1,99)
                    """,
                    cancellationToken);
            }

            if (dependencies)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRules` (`Id`,`GraphId`,`Partition`,`Storage`,`Enabled`,`Visible`)
                    VALUES (1,7,'ALPHA',101,1,1),(2,7,'ALPHA',102,1,0),(3,7,'BETA',101,1,1)
                    """,
                    cancellationToken);
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }
}
