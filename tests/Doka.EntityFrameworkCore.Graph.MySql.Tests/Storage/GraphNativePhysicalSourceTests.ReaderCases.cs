namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Uses genuine and substituted readers at the range and bounded-page boundaries.</summary>
    public static TheoryData<string, string, bool, bool> ReaderCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "wrap",
                        "suppress",
                        "rewrite",
                        "throw",
                        "dispose",
                    })
                {
                    cases.Add(target.Alias, mode, false, false);
                    cases.Add(target.Alias, mode, true, false);
                    cases.Add(target.Alias, mode, true, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Redirects a genuinely empty requested range to another actual native key.</summary>
    public static TheoryData<string, string, bool> RedirectCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var stage in new[] { "initialized", "executing" })
                {
                    cases.Add(target.Alias, stage, false);
                    cases.Add(target.Alias, stage, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises empty and populated native gap protection without elapsed-time assertions.</summary>
    public static TheoryData<string, bool> RangeCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Exercises execution-owned bounds and the actual caller cancellation token.</summary>
    public static TheoryData<string, string> BudgetCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { "retained", "examined", "elapsed", "cancel" })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses roundtripping and lossy model decoders over the same genuine native primary keys.</summary>
    public static TheoryData<string, bool> ConvertedKeyCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Uses the actual native reader callbacks on one bounded point-group result.</summary>
    public static TheoryData<string, string> PointReaderCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "wrap",
                        "suppress",
                        "rewrite",
                        "throw",
                        "dispose",
                    })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Mutates actual point parameters in each final native command callback.</summary>
    public static TheoryData<string, string> PointParameterCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "initialized");
                cases.Add(target.Alias, "executing");
            }

            return cases;
        }
    }

    /// <summary>Uses too many mask groups and an incomplete actual primary-key tuple.</summary>
    public static TheoryData<string, bool> PointBoundCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<PhysicalRow>();
        row
            .ToTable("PhysicalRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Ordinal,
            value.Token,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Token)
            .HasMaxLength(16);

        row
            .Property(value => value.Id)
            .HasConversion<GuidToStringConverter>()
            .HasColumnType("char(36)");

        row
            .Property(value => value.Code)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(64);

        row
            .Property(value => value.Kind)
            .HasMaxLength(4)
            .UseCollation("utf8mb4_unicode_ci");

        row.HasQueryFilter(value => value.Ordinal < 0);
    }

    private static void ConfigureLeaves(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<LeafRow>();
        row
            .ToTable("PhysicalLeaves")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Ordinal,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .HasDiscriminator<string>("Kind")
            .HasValue<SelectedLeaf>("S")
            .HasValue<OtherLeaf>("O");

        row
            .Property<string>("Kind")
            .HasMaxLength(4);

        row.HasQueryFilter(value => value.Ordinal < 0);
        model
            .Entity<SelectedLeaf>()
            .Property(value => value.Required)
            .HasMaxLength(64);
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.AddRange(
            Row("Alpha", 1, 1, "one", "D"),
            Row("Alpha", 1, 1, "two", "U", 2),
            Row("Alpha", 1, 2, "three", "d", 3),
            Row("other", 1, 4, "outside", "D"));

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static PhysicalRow Row(
        string scope,
        int ordinal,
        byte token,
        string code,
        string kind,
        int? id = null
    ) => new()
    {
        Scope = scope,
        Ordinal = ordinal,
        Token = [token],
        Id = new Guid(id ?? token, 0, 0, new byte[8]),
        Code = new NativeCode(code),
        Kind = kind,
    };

    private static IEntityType Metadata(
        DbContext context
    ) => context.Model.FindEntityType(typeof(PhysicalRow))
        ?? throw new InvalidOperationException("The actual physical test table is absent.");

    private static IProperty Property(
        IEntityType metadata,
        string name
    ) => metadata.FindProperty(name)
        ?? throw new InvalidOperationException("The actual physical test property is absent.");

    private static ValueTask<MySqlGraphMutationScope> OpenAsync(
        NativeContext context,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationScope.OpenAsync(
        context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding,
        execution,
        boundary,
        cancellationToken);

    private static bool IsPhysical(
        string sql
    ) => sql.Contains("FROM `PhysicalRows`", StringComparison.Ordinal);

    private static bool IsMaximum(
        string sql
    ) => sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal);

    private static bool IsPayload(
        string sql
    ) => sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal);

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
