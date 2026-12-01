namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>Pairs Host syntax with genuine native constraints and deliberate representation drift.</summary>
    private static readonly (string Expected, string Installed, bool Equivalent)[] s_hostCheckRepresentations =
    [
        (" ( `HostNumber`\t >\n0 ) ", "`HostNumber` > 0", true),
        ("`hostnumber` > 0", "`HostNumber` > 0", true),
        ("`HostNumber` /* ordinary trivia */ > 0", "`HostNumber` > 0", true),
        ("`HostNumber` > 0", "`HostNumber` >= 0", false),
        ("`HostNumber` > 0", "`HostNumber` > 1", false),
        ("`OwnerAddress0` = 1", "`OwnerAddress0` = '1'", false),
        ("`HostNumber` = 1", "`HostNumber` = '1'", true),
        ("`HostNumber` > 0", "`TRUE` > 0", false),
        ("`TRUE` > 0", "TRUE > 0", false),
        ("`NULL` IS NOT NULL", "NULL IS NOT NULL", false),
        ("`OwnerAddress0` <> 'a b'", "`OwnerAddress0` <> 'ab'", false),
        ("`OwnerAddress0` <> 'A'", "`OwnerAddress0` <> 'a'", false),
        ("`OwnerAddress0` <> 'a\\\\b'", "`OwnerAddress0` <> 'ab'", false),
        ("`OwnerAddress0` <> 'a''b'", "`OwnerAddress0` <> 'ab'", false),
        ("`HostNumber` /*!100000 + 1 */ > 0", "`HostNumber` > 0", false),
        ("`HostNumber` > 0 AND (`TRUE` > 0 OR `NULL` > 0)",
            "(`HostNumber` > 0 AND `TRUE` > 0) OR `NULL` > 0", false),
        ("`OwnerAddress0` = CONVERT(X'6163636570746564' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            "`OwnerAddress0` = CONVERT(0x6163636570746564 USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            true),
        ("`OwnerAddress0` = CONVERT(X'6163636570746564' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            "`OwnerAddress0` = CONVERT(0x6163636570746564 USING utf8mb4) COLLATE utf8mb4_bin", false),
        ("""
            `OwnerAddress0` = CONVERT(CONVERT(X'6163636570746564' USING utf8mb3) USING utf8mb4)
            COLLATE utf8mb4_unicode_ci
            """,
            """
            `OwnerAddress0` = CONVERT(CONVERT(0x6163636570746564 USING utf8mb3) USING
            utf8mb4) COLLATE utf8mb4_unicode_ci
            """, true),
    ];

    /// <summary>Uses actual selected profiles for the pinned mapping and native-printer probe.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Pairs real server profiles with actual text domains and caller SQL modes.</summary>
    public static TheoryData<string, string, string, string> GraphLiteralDomains
    {
        get
        {
            var result = new TheoryData<string, string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var domain in new[]
                    {
                        ("utf8mb4", "utf8mb4_unicode_ci"),
                        ("utf8mb4", "utf8mb4_bin"),
                        ("utf8mb3", "utf8mb3_general_ci"),
                        ("latin1", "latin1_swedish_ci"),
                    })
                {
                    foreach (var mode in new[] { "", "NO_BACKSLASH_ESCAPES", "ANSI_QUOTES,NO_BACKSLASH_ESCAPES" })
                    {
                        result.Add(target.Alias, domain.Item1, domain.Item2, mode);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Uses observable installed-shape changes on each actual selected native profile.</summary>
    public static TheoryData<string, string> InstalledShapes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var shape in new[]
                    {
                        "valid",
                        "default",
                        "generated",
                        "nullable",
                        "collation",
                        "extra-column",
                        "extra-check",
                        "foreign-action",
                    })
                {
                    result.Add(target.Alias, shape);
                }
            }

            return result;
        }
    }

    /// <summary>Pairs actual profiles with unrelated admitted Host additions to the owned private table.</summary>
    public static TheoryData<string, string> HostProducers
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var producer in new[] { "default", "computed", "nullable" })
                {
                    result.Add(target.Alias, producer);
                }
            }

            return result;
        }
    }

    /// <summary>Pairs actual profiles with Host CHECK spellings that keep the declared semantics.</summary>
    public static TheoryData<string, string, string> EquivalentHostCheckRepresentations
        => HostCheckRepresentations(true);

    /// <summary>Pairs actual profiles with Host CHECK spellings that drift from the declared semantics.</summary>
    public static TheoryData<string, string, string> ChangedHostCheckRepresentations => HostCheckRepresentations(false);

    /// <summary>Exercises ordinary Host literals under the actual caller modes and native catalog printer.</summary>
    public static TheoryData<string, string, string> HostCheckModes
    {
        get
        {
            var result = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { "", "NO_BACKSLASH_ESCAPES", "ANSI_QUOTES,NO_BACKSLASH_ESCAPES" })
                {
                    foreach (var value in new[] { "a\\b", "a'b", "\t x " })
                    {
                        result.Add(target.Alias, mode, value);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Pairs actual profiles with successful transfer and a real later constraint failure.</summary>
    public static TheoryData<string, bool> ColumnOwnershipCases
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

    private static TheoryData<string, string, string> HostCheckRepresentations(
        bool equivalent
    )
    {
        var result = new TheoryData<string, string, string>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];

            foreach (var (expected, installed, kept) in s_hostCheckRepresentations)
            {
                if (kept == equivalent)
                {
                    result.Add(target.Alias, expected, installed);
                }
            }
        }

        return result;
    }

    private static void ConfigureStorage(
        ModelBuilder model
    ) => ConfigureStorageModel(model, false);

    private static void ConfigureStorageModel(
        ModelBuilder model,
        bool filtered
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<StorageOwner>()
            .ToTable("PrivateStorageOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StorageOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StorageOwner>()
            .Property(row => row.Code)
            .HasMaxLength(96)
            .IsRequired();

        model.HasGraph<StorageGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<StorageOwner>(node =>
            {
                node
                    .HasNodeKey(row => row.Code)
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("NativePrivateStorage"));

                if (filtered)
                {
                    node.WhereSource(row => row.Id >= 0);
                }
            });
        });
    }

    private static async Task InsertPrinterValueAsync(
        NativeContext context,
        string table,
        string value,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $$"""
            INSERT INTO {{context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table)}} (`Value`)
            VALUES (@value)
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@value";
        parameter.Value = value;
        command.Parameters.Add(parameter);
        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static Task<string> CheckClauseAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    ) => ReadCheckClauseAsync(context, table, $$"""{{table}}Check""", true, cancellationToken);

    /// <summary>Reads the actual table-owned CHECK through the catalog relationship shared by both engines.</summary>
    internal static async Task<string> ReadCheckClauseAsync(
        NativeContext context,
        string table,
        string name,
        bool hexadecimal,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{(hexadecimal
                ? "HEX(c.CHECK_CLAUSE)"
                : "c.CHECK_CLAUSE")}}
            FROM information_schema.TABLE_CONSTRAINTS t JOIN information_schema.CHECK_CONSTRAINTS c ON
            c.CONSTRAINT_SCHEMA=t.CONSTRAINT_SCHEMA AND c.CONSTRAINT_NAME=t.CONSTRAINT_NAME
            WHERE t.TABLE_SCHEMA=DATABASE() AND t.TABLE_NAME=@table AND t.CONSTRAINT_TYPE='CHECK' AND
            t.CONSTRAINT_NAME=@constraint
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        var constraint = command.CreateParameter();
        constraint.ParameterName = "@constraint";
        constraint.Value = name;
        command.Parameters.Add(constraint);

        return (string)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("The genuine native CHECK metadata row is absent."));
    }

    private static async Task<string> ShowCreateAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SHOW CREATE TABLE {{context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table)}}
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.IsType<MySqlDataReader>(reader);
        Assert.True(await reader.ReadAsync(cancellationToken));
        var sql = reader.GetString(1);
        Assert.False(await reader.ReadAsync(cancellationToken));

        return sql;
    }
}
