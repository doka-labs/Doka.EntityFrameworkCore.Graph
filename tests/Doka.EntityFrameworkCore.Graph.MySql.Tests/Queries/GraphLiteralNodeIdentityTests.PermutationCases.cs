namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    public static TheoryData<string, bool, string> PermutationCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(target.Alias, installed, "path");
                    cases.Add(target.Alias, installed, "reachability");
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, string, int> WitnessCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var converted in new[] { false, true })
                {
                    var checkViolation = target.IsMariaDb
                        ? 4025
                        : 3819;

                    cases.Add(target.Alias, converted, "wrong-kind", checkViolation);
                    cases.Add(target.Alias, converted, "wrong-id-locator", 1452);
                    cases.Add(target.Alias, converted, "partial-null", checkViolation);
                    cases.Add(target.Alias, converted, "all-null", checkViolation);
                    cases.Add(target.Alias, converted, "two-selected", checkViolation);
                    cases.Add(target.Alias, converted, "cross-scope", checkViolation);
                    cases.Add(target.Alias, converted, "wrong-original", 1452);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, byte, int, byte, int, int> PathCases
    {
        get
        {
            var cases = new TheoryData<string, bool, byte, int, byte, int, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(
                        target.Alias,
                        installed,
                        0,
                        42,
                        1,
                        42,
                        1);

                    cases.Add(
                        target.Alias,
                        installed,
                        0,
                        42,
                        1,
                        43,
                        2);

                    cases.Add(
                        target.Alias,
                        installed,
                        1,
                        42,
                        0,
                        42,
                        -1);

                    cases.Add(
                        target.Alias,
                        installed,
                        0,
                        43,
                        1,
                        43,
                        -1);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, byte, int, long, bool> LookupCases
    {
        get
        {
            var cases = new TheoryData<string, byte, int, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 0, 42, 9, true);
                cases.Add(target.Alias, 1, 42, 9, true);
                cases.Add(target.Alias, 0, 99, 9, false);
                cases.Add(target.Alias, 1, 42, 10, false);
            }

            return cases;
        }
    }

    private static void ConfigurePermutation(
        ModelBuilder model,
        bool installed
    )
    {
        ConfigurePermutationRows(model);

        var user = GraphKey.Components(
            (ByteKey key) => new
            {
                key.Kind,
                key.Id,
            },
            parts => new ByteKey(parts.Kind, parts.Id));

        var group = GraphKey.Components(
            (ByteKey key) => new
            {
                key.Id,
                key.Kind,
            },
            parts => new ByteKey(parts.Kind, parts.Id));

        model.HasGraph<ByteGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(row => row.HasGraphKey(value => value.Id));
            graph.HostNodes<ByteUser>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(
                    user,
                    value => new
                    {
                        Kind = (byte)0,
                        value.Id,
                    }));

            graph.HostNodes<ByteGroup>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(
                    group,
                    value => new
                    {
                        value.Id,
                        Kind = (byte)1,
                    }));

            graph.Edges<ByteEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(
                    user,
                    value => new
                    {
                        Kind = (byte)0,
                        Id = value.FromId,
                    })
                .HasTarget(
                    user,
                    value => new
                    {
                        Kind = (byte)1,
                        Id = value.ToId,
                    }));

            if (installed)
            {
                graph.UseInstalledWorksets("PermWork");
            }
        });
    }

    private static void ConfigurePermutationRows(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("ByteScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ByteUser>()
            .ToTable("ByteUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<ByteGroup>()
            .ToTable("ByteGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<ByteEdge>()
            .ToTable("ByteEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            });
    }

    private static Task<int> InsertWitnessArc(
        NativeContext context,
        string variant,
        CancellationToken cancellationToken,
        bool converted = false
    )
    {
        var fromKind = variant == "wrong-kind"
            ? (byte)1
            : (byte)0;

        var fromTenant = variant switch
        {
            "all-null" => null,
            _ => (long?)(variant switch
            {
                "cross-scope" => 8,
                _ => 7,
            }),
        };

        long? fromSource = variant is "all-null"
            ? null
            : 9;

        var fromId = variant switch
        {
            "all-null" => null,
            _ => (Guid?)(variant switch
            {
                "wrong-id-locator" => IdFor(43),
                _ => IdFor(42),
            }),
        };

        long? fromLocator = variant is "partial-null" or "all-null"
            ? null
            : 1;

        long? unselectedTenant = variant == "two-selected"
            ? 7
            : null;

        long? unselectedSource = variant == "two-selected"
            ? 9
            : null;

        Guid? unselectedId = variant == "two-selected"
            ? IdFor(42)
            : null;

        long? unselectedLocator = variant == "two-selected"
            ? 1
            : null;

        var canonicalFrom = variant == "wrong-id-locator"
            ? IdFor(43)
            : IdFor(42);

        long? originalLocator = variant == "wrong-original"
            ? 999
            : 1;

        object canonicalValue = converted
            ? canonicalFrom.ToString("D")
            : canonicalFrom;

        object? selectedValue = converted
            ? fromId?.ToString("D")
            : fromId;

        object? unselectedValue = converted
            ? unselectedId?.ToString("D")
            : unselectedId;

        object targetValue = converted
            ? IdFor(42)
                .ToString("D")
            : IdFor(42);

        return context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjSimpleArc
                (S0,S1,Generation,Kind,Orientation,F0,F1,T0,T1,Source,E2_0,E2_1,E2_2,
                 From2_0,From2_1,From2_2,From2_3,From1_0,From1_1,From1_2,From1_3,
                 To1_0,To1_1,To1_2,To1_3)
            VALUES ({7L},{9L},{1UL},{(byte)0},{(byte)0},{fromKind},{canonicalValue},{(byte)1},{targetValue},
                {2},{7L},{9L},{originalLocator},{fromTenant},{fromSource},{selectedValue},{fromLocator},
                {unselectedTenant},{unselectedSource},{unselectedValue},{unselectedLocator},
                {7L},{9L},{targetValue},{1L})
            """,
            cancellationToken);
    }

    private static async Task SeedRecursiveAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(
            new LiteralScope
            {
                Tenant = 7,
                Source = 9,
            });

        seed.AddRange(
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 2,
                Id = IdFor(43),
                Enabled = true,
            });

        seed.Add(
            new LiteralUserUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                FromId = IdFor(42),
                ToId = IdFor(43),
            });

        await seed.SaveChangesAsync(cancellationToken);
    }
}
