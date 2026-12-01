namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    /// <summary>Gets both DDL modes, finite kinds and domains crossing the ENUM/SET storage boundaries.</summary>
    public static TheoryData<string, string, bool> Domains
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var profile in new[] { "enum", "set", "enum257", "set64" })
                {
                    data.Add(targets[index].Alias, profile, false);
                    data.Add(targets[index].Alias, profile, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets nonauthoritative Host reader controls and actual original-owner cleanup failures.</summary>
    public static TheoryData<string, bool, string> Failures
    {
        get
        {
            var data = new TheoryData<string, bool, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var schedule in new[] { "read", "cancel", "truncated", "cleanup" })
                {
                    data.Add(targets[index].Alias, false, schedule);
                    data.Add(targets[index].Alias, true, schedule);
                }
            }

            return data;
        }
    }

    /// <summary>Gets both actual cleanup owners for cancellation of the provided operation token.</summary>
    public static TheoryData<string, bool> CancellationOwners
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, false);
                data.Add(targets[index].Alias, true);
            }

            return data;
        }
    }

    /// <summary>Gets nonbase objects exposed by each native catalog's actual observation capability.</summary>
    public static TheoryData<string, string> ResolvedObjects
    {
        get
        {
            var data = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index].ServerVersion >= new Version(11, 4))
                {
                    data.Add(targets[index].Alias, "temporary");
                }

                data.Add(targets[index].Alias, "view");
            }

            return data;
        }
    }

    /// <summary>Gets native least-privilege table and column SELECT profiles without extra SHOW grants.</summary>
    public static TheoryData<string, bool> SelectGrantCases
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, true);
                data.Add(targets[index].Alias, false);
            }

            return data;
        }
    }

    private async Task<FiniteFixture> CreateAsync(
        string target,
        string profile,
        bool noBackslashEscapes,
        IInterceptor? interceptor,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);

        try
        {
            var labels = ProfileLabels(profile);
            var set = profile.StartsWith("set", StringComparison.Ordinal);
            var declaration = Declaration(labels, set, noBackslashEscapes);
            var options = new DbContextOptionsBuilder<NativeContext>();
            database.ConfigureOptions(options, pooling: false, reset: true);

            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }

            var context = new NativeContext(options.Options)
            {
                Configuration = model =>
                {
                    NativeGraphDefinitions.ConfigureScalar(model);
                    model
                        .Entity<FiniteValue>()
                        .ToTable("FiniteValues")
                        .UseStorageEngine("InnoDB")
                        .HasKey(row => row.Id);

                    model
                        .Entity<FiniteValue>()
                        .Property(row => row.Id)
                        .ValueGeneratedNever();

                    model
                        .Entity<FiniteValue>()
                        .Property(row => row.Value)
                        .HasColumnType(declaration)
                        .UseCollation("utf8mb4_unicode_ci")
                        .IsRequired();
                },
                EngineVersion = database.Target.ServerVersion,
            };

            database.TrackContext(context);
            var transport = new MySqlConnectionStringBuilder(
                context.Database.GetDbConnection()
                    .ConnectionString)
            {
                NoBackslashEscapes = noBackslashEscapes,
                IgnorePrepare = false,
            };

            context.Database.SetConnectionString(transport.ConnectionString);
            await context.Database.OpenConnectionAsync(cancellationToken);
            await context.Database.ExecuteSqlRawAsync(
                "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')",
                cancellationToken);

            var mode = noBackslashEscapes
                ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
                : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

            await context.Database.ExecuteSqlRawAsync(mode, cancellationToken);
            await context.Database.EnsureCreatedAsync(cancellationToken);
            await using var insert = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            insert.CommandText = "INSERT INTO `FiniteValues` (`Id`,`Value`) VALUES (@id,@member)";
            var id = insert.CreateParameter();
            id.ParameterName = "@id";
            id.DbType = DbType.Int32;
            var member = insert.CreateParameter();
            member.ParameterName = "@member";
            member.DbType = DbType.UInt64;
            insert.Parameters.Add(id);
            insert.Parameters.Add(member);
            await insert.PrepareAsync(cancellationToken);

            for (var index = 0; index < labels.Length; index++)
            {
                // WHY: Numeric assignment establishes actual native ordinals independently
                // of model-DDL decoding and avoids the textual ambiguity of the empty SET member.
                id.Value = index + 1;
                member.Value = set
                    ? 1UL << index
                    : (ulong)(index + 1);

                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            var property = context
                    .Model
                    .FindEntityType(typeof(FiniteValue))
                    ?.FindProperty(nameof(FiniteValue.Value))
                ?? throw new InvalidOperationException("The actual finite fixture property is absent.");

            return new FiniteFixture(database, context, property, labels);
        }
        catch (Exception failure)
        {
            var actual = await GraphReadCleanup.CaptureAsync(database, failure);
            GraphReadCleanup.Throw(actual);

            throw;
        }
    }

    private static string[] ProfileLabels(
        string profile
    )
    {
        if (profile is "enum257" or "set64")
        {
            var labels = new string[profile is "set64"
                ? 64
                : 257];

            for (var index = 0; index < labels.Length - 1; index++)
            {
                labels[index] = "member" + index.ToString("D3", CultureInfo.InvariantCulture);
            }

            labels[^1] = "\U0001F600";

            return labels;
        }

        return ["plain", "\U0001F600", "quote'back\\slash", "", "nul\0line\n\r\t\b" + (char)0x001A];
    }

    private static string Declaration(
        string[] labels,
        bool set,
        bool noBackslashEscapes
    )
    {
        var members = new string[labels.Length];

        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index]
                .Replace("'", "''", StringComparison.Ordinal);

            members[index] = $$"""
                '{{
                    (noBackslashEscapes
                        ? label
                        : label
                            .Replace("\\", "\\\\", StringComparison.Ordinal)
                            .Replace("\0", "\\0", StringComparison.Ordinal)
                            .Replace("\n", "\\n", StringComparison.Ordinal)
                            .Replace("\r", "\\r", StringComparison.Ordinal)
                            .Replace("\t", "\\t", StringComparison.Ordinal)
                            .Replace("\b", "\\b", StringComparison.Ordinal)
                            .Replace(((char)0x001A).ToString(), "\\Z", StringComparison.Ordinal))
                }}'
                """;
        }

        return $$"""{{(set ? "set(" : "enum(")}}{{string.Join(",", members)}})""";
    }

    private static async Task<(MySqlGraphNativeColumnFacts.Column[]? Columns, Exception? Failure)>
        MutationObservationAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            MySqlGraphMutationBoundary boundary,
            CancellationToken cancellationToken,
            CancellationToken cleanupCancellationToken
        )
    {
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        MySqlGraphNativeColumnFacts.Column[]? columns = null;
        var failure = await Record.ExceptionAsync(async () =>
        {
            columns = await MySqlGraphNativeColumnFacts.ReadAsync(
                scope,
                [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
                cancellationToken);
        });

        if (failure is null)
        {
            await scope.CompleteAsync(cleanupCancellationToken);
        }
        else
        {
            await scope.CompensateAsync(failure, cleanupCancellationToken);
        }

        return (columns, failure);
    }

    private static async Task<(MySqlGraphNativeColumnFacts.Column[]? Columns, Exception? Failure)>
        ReadObservationAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
    {
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        MySqlGraphNativeColumnFacts.Column[]? columns = null;
        var failure = await Record.ExceptionAsync(async () =>
        {
            columns = await MySqlGraphNativeColumnFacts.ReadAsync(
                session,
                [new MySqlGraphNativeColumnFacts.Address(null, "FiniteValues", "Value")],
                cancellationToken);
        });

        return (columns, failure);
    }

    private static async Task<string[]> StoredMembersAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT `Value` FROM `FiniteValues` ORDER BY `Id`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private static async Task<int> CountGraphsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT COUNT(*) FROM `NativeGraphs`";

        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task<int> OtherGraphCountAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        return await CountGraphsAsync(context, cancellationToken);
    }

    private static async Task<long[]> NativeGraphIdsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT `Id` FROM `NativeGraphs` ORDER BY `Id`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<long> values = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetInt64(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }
}
