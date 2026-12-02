namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    /// <summary>Separates typed, converted, named and selected-leaf TPH roots.</summary>
    public static TheoryData<string, string> Profiles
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
                foreach (var profile in new[] { "flat", "converted", "shared", "tph" })
                {
                    cases.Add(target.Alias, profile);
                }
            }

            return cases;
        }
    }

    /// <summary>Tests genuinely old views under both explicit native snapshot settings.</summary>
    public static TheoryData<string, string, bool> FreshnessProfiles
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
                foreach (var profile in new[] { "flat", "converted", "shared", "tph" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates real update/delete conflicts under each actual locking clause.</summary>
    public static TheoryData<string, bool, bool> Locks
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var updateLock in new[] { false, true })
                {
                    cases.Add(target.Alias, updateLock, false);
                    cases.Add(target.Alias, updateLock, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates operation cancellation from retained-state exhaustion.</summary>
    public static TheoryData<string, bool> Interruptions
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

    /// <summary>Distinguishes missing, partial and null required physical address inputs.</summary>
    public static TheoryData<string, string> InvalidAddresses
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
                cases.Add(target.Alias, "count");
                cases.Add(target.Alias, "partial");
                cases.Add(target.Alias, "null");
            }

            return cases;
        }
    }

    /// <summary>Separates actual source/global predicates that vary without any protected row changing.</summary>
    public static TheoryData<string, string> VolatilePredicates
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
                foreach (var profile in new[]
                    {
                        "random",
                        "global-utc",
                        "local",
                        "global-today",
                        "offset-utc",
                        "global-offset-local",
                    })
                {
                    cases.Add(target.Alias, profile);
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises complete point and scope cursors above each unsigned type's signed range.</summary>
    public static TheoryData<string, string, bool> UnsignedRoots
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
                foreach (var profile in new[] { "uint", "ulong" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates changed participation and physical absence after establishing a real old view.</summary>
    public static TheoryData<string, string, string> ParticipationChanges
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "flat", "converted", "shared", "tph" })
                {
                    cases.Add(target.Alias, profile, "disabled");
                    cases.Add(target.Alias, profile, "deleted");
                    cases.Add(target.Alias, profile, "missing");
                }
            }

            return cases;
        }
    }

    /// <summary>Observes later participating, excluded and sibling rows under actual one-row scope pages.</summary>
    public static TheoryData<string, string, long> ScopedFootprints
    {
        get
        {
            var cases = new TheoryData<string, string, long>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "flat", 102);
                cases.Add(target.Alias, "flat", 103);
                cases.Add(target.Alias, "tph", 102);
                cases.Add(target.Alias, "tph", 103);
                cases.Add(target.Alias, "tph", 107);
            }

            return cases;
        }
    }

    private static async Task<string> ExplainAsync(
        NativeContext host,
        NativeCommandObservation page,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = MySqlExplainFacts.LinearJsonText(page.Sql);

        // WHY: Replay the captured page parameters in their original native binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < page.Parameters.Count; index++)
        {
            var value = page.Parameters[index];
            command.Parameters.Add(
                new MySqlParameter
                {
                    ParameterName = value.Name,
                    DbType = value.DbType,
                    MySqlDbType = Enum.Parse<MySqlDbType>(value.NativeType),
                    Size = value.Size,
                    Precision = value.Precision,
                    Scale = value.Scale,
                    Value = value.Value ?? DBNull.Value,
                });
        }

        return await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string profile,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, profile),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();
            seed.AddRange(
                new CurrentScope
                {
                    Tenant = 1,
                    Graph = 7,
                },
                new CurrentScope
                {
                    Tenant = 1,
                    Graph = 8,
                },
                new CurrentScope
                {
                    Tenant = 2,
                    Graph = 7,
                });

            var rows = new[]
            {
                Row(profile, 101, IdFor(1), "before"),
                Row(profile, 102, IdFor(2), "second"),
                Row(profile, 103, IdFor(3), "disabled", enabled: false),
                Row(profile, 104, IdFor(4), "deleted", deleted: true),
                Row(profile, 105, IdFor(5), "other-scope", graph: 8),
                Row(profile, 106, IdFor(6), "other-tenant", tenant: 2),
            };

            if (profile is "shared")
            {
                seed
                    .Set<CurrentRow>(SharedName)
                    .AddRange(rows);
            }
            else
            {
                // WHY: The callee only reads this params array; nothing is stored into it.
                // ReSharper disable once CoVariantArrayConversion
                seed.AddRange(rows);
            }

            if (profile is "tph")
            {
                seed.Add(
                    new CurrentSibling
                    {
                        Tenant = 1,
                        Graph = 7,
                        StorageId = 107,
                        PublicId = IdFor(7),
                        Enabled = true,
                        Payload = "sibling",
                    });
            }

            await seed.SaveChangesAsync(cancellationToken);

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private static CurrentRow Row(
        string profile,
        long storage,
        Guid id,
        string payload,
        bool enabled = true,
        bool deleted = false,
        long tenant = 1,
        long graph = 7
    )
    {
        var row = profile is "tph"
            ? new CurrentLeaf { Note = "leaf-note" }
            : new CurrentRow();

        row.Tenant = tenant;
        row.Graph = graph;
        row.StorageId = storage;
        row.UIntId = uint.MaxValue - (uint)(107 - storage);
        row.ULongId = ulong.MaxValue - (ulong)(107 - storage);
        row.PublicId = id;
        row.Enabled = enabled;
        row.Deleted = deleted;
        row.Payload = payload;

        return row;
    }

    private static IQueryable<CurrentRow> Query(
        NativeContext context,
        string profile
    ) => profile switch
    {
        "shared" => context.Set<CurrentRow>(SharedName),
        "tph" => context.Set<CurrentLeaf>(),
        _ => context.Set<CurrentRow>(),
    };

    private static GraphSourceDescriptor Source(
        NativeContext context
    ) => GraphModelMapping
        .Get(
            context.Model,
            typeof(CurrentGraph))
        .Sources
        .Single(source => source.Kind is GraphSourceKind.HostNode);

    private static IQueryable<string?> OrdinaryPayload(
        NativeContext context,
        GraphSourceDescriptor source,
        Guid id
    )
    {
        var root = MySqlGraphSourceQuery.Root(context, source, GraphInstanceKey.Of(s_scope));
        var row = Expression.Parameter(source.Metadata.ClrType, "ordinary");
        var identity = GraphRelationalProjection.Property(row, source.Metadata.FindProperty("PublicId")!);
        root = MySqlGraphSourceQuery.Where(
            root,
            Expression.Lambda(
                GraphRelationalProjection.Equal(
                    identity,
                    GraphRelationalProjection.Parameter(id, typeof(Guid))),
                row));

        return MySqlGraphSourceQuery.Select<string?>(
            root,
            Expression.Lambda(GraphRelationalProjection.Property(row, source.Metadata.FindProperty("Payload")!), row));
    }
}
