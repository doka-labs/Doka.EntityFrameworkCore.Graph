namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPathExecutionTests
{
    /// <summary>Gets literal direction, cycle, self-edge and isolated-node cases for both public terminals.</summary>
    public static TheoryData<string, string, long, long, int, bool> SimpleCases
    {
        get
        {
            var data = new TheoryData<string, string, long, long, int, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var item in s_simpleCases)
                {
                    foreach (var shortest in new[] { false, true })
                    {
                        data.Add(
                            targets[targetIndex].Alias,
                            item.Profile,
                            item.From,
                            item.To,
                            item.MinimumHops,
                            shortest);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>Gets typed parallel-edge, opposite-edge, cycle and reflexive cases for both terminals.</summary>
    public static TheoryData<string, long, long, int, bool> ParallelCases
    {
        get
        {
            var data = new TheoryData<string, long, long, int, bool>();
            var targets = MariaDbTarget.Selected();
            var cases = new (long From, long To, int Hops)[]
            {
                (1, 3, 2),
                (1, 2, 1),
                (2, 1, 1),
                (3, 3, 0),
                (4, 4, 0),
                (3, 1, -1),
            };

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var item in cases)
                {
                    foreach (var shortest in new[] { false, true })
                    {
                        data.Add(targets[targetIndex].Alias, item.From, item.To, item.Hops, shortest);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>Gets two full physical-source pages with either a unique late witness or exact-budget EOF.</summary>
    public static TheoryData<string, bool, bool> PagingCases
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var reachable in new[] { false, true })
                {
                    foreach (var shortest in new[] { false, true })
                    {
                        data.Add(targets[targetIndex].Alias, reachable, shortest);
                    }
                }
            }

            return data;
        }
    }

    private static void AssertSimpleWitness(
        GraphPath<long, long, SimpleEdgeKey<long>> path,
        long source,
        long destination,
        string profile
    )
    {
        Assert.Equal(source, path.Start.Key);
        Assert.Equal(destination, path.End.Key);

        for (var index = 0; index < path.Count; index++)
        {
            var step = path[index];
            Assert.Equal(
                index == 0
                    ? source
                    : path[index - 1].To.Key,
                step.From.Key);

            Assert.Equal(FixtureGraphId, step.Edge.Graph.Key);

            if (profile == "directed")
            {
                Assert.Contains((step.Edge.Source, step.Edge.Target), GraphDirectReadTests.LiteralEdges);
                Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
            }
            else
            {
                var originals = profile == "mixed"
                    ? s_mixed
                    : s_undirected;

                Assert.Single(
                    originals,
                    edge => edge.From == step.Edge.Source
                        && edge.To == step.Edge.Target
                        && edge.Kind == step.Edge.Kind);
            }

            Assert.Equal(step.Edge.Source, step.Edge.Key.First);
            Assert.Equal(step.Edge.Target, step.Edge.Key.Second);
            Assert.Equal(step.Edge.Kind, step.Edge.Key.Kind);
            Assert.Equal(
                step.IsReversed
                    ? step.Edge.Target
                    : step.Edge.Source,
                step.From.Key);

            Assert.Equal(
                step.IsReversed
                    ? step.Edge.Source
                    : step.Edge.Target,
                step.To.Key);

            if (step.Edge.Kind is EdgeKind.Directed
                || step.Edge.Source == step.Edge.Target)
            {
                Assert.False(step.IsReversed);
            }
        }
    }

    private static void AssertReadOwnership(
        NativeDatabase database,
        NativeContext context,
        IDbContextTransaction transaction
    )
    {
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    private static void AssertBoundedOriginalPages(
        IReadOnlyList<NativeCommandObservation> commands,
        string table
    )
    {
        var pages = commands
            .Where(command => HasRootParameter(command)
                && Regex.IsMatch(
                    command.Sql,
                    @"\ASELECT\s+`[^`]+`\.`StorageId`\s+FROM\s+`" + table + "`",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
            .ToArray();

        Assert.NotEmpty(pages);
        Assert.DoesNotContain(pages[0].Parameters, parameter => parameter.Name.TrimStart('@') == "seek_l0");

        foreach (var page in pages)
        {
            Assert.Contains("ORDER BY", page.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OFFSET", page.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.InRange(ReadSqlBound(page, "LIMIT"), 1L, 128L);
            Assert.DoesNotContain(
                page.Parameters,
                parameter => parameter
                        .Name
                        .TrimStart('@')
                        .StartsWith("seek_l", StringComparison.Ordinal)
                    && parameter.Name.TrimStart('@') != "seek_l0");
        }
    }

    private static bool HasPhysicalSeek(
        NativeCommandObservation command,
        long expected
    ) => command.Sql.Contains("@seek_l0", StringComparison.Ordinal)
        && command.Parameters.Any(parameter => parameter.Name.TrimStart('@') == "seek_l0"
            && parameter is { DbType: DbType.Int64, NativeType: "Int64", Value: long actual }
            && actual == expected);

    private static bool HasRootParameter(
        NativeCommandObservation command
    ) => command.Parameters.Any(parameter => parameter is { DbType: DbType.Int64, Value: 1L });

    /// <summary>Reads observed pagination bounds independently of the literal graph-answer expectations.</summary>
    private static long ReadSqlBound(
        NativeCommandObservation command,
        string keyword
    )
    {
        var match = Regex.Match(
            command.Sql,
            @"\b" + keyword + @"\s+(?<value>@\w+|\d+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return 0;
        }

        var value = match.Groups["value"].Value;

        if (!value.StartsWith('@'))
        {
            return long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        var parameter = Assert.Single(
            command.Parameters,
            item =>
                string.Equals(item.Name.TrimStart('@'), value.TrimStart('@'), StringComparison.Ordinal));

        return parameter.Value switch
        {
            int number => number,
            long number => number,
            _ => throw new InvalidOperationException("Expected an integer pagination parameter."),
        };
    }

    internal static async Task SeedSimpleAsync(
        NativeDatabase database,
        string profile,
        CancellationToken cancellationToken
    )
    {
        if (profile == "directed")
        {
            await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);

            return;
        }

        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = FixtureGraphId });
        var nodes = profile == "mixed"
            ? new long[]
            {
                1,
                2,
                3,
                4,
                5,
                6,
            }
            : new long[]
            {
                3,
                4,
                5,
                8,
                9,
            };

        foreach (var node in nodes)
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                });
        }

        var originals = profile == "mixed"
            ? s_mixed
            : s_undirected;

        for (var index = 0; index < originals.Length; index++)
        {
            var original = originals[index];
            seed.Add(
                new OrientationEdge
                {
                    StorageId = 7000 - index * 17,
                    GraphId = FixtureGraphId,
                    FromId = original.From,
                    ToId = original.To,
                    Kind = original.Kind,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedParallelAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = FixtureGraphId });

        foreach (var node in new long[] { 1, 2, 3, 4 })
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                });
        }

        for (var index = 0; index < s_parallel.Length; index++)
        {
            var original = s_parallel[index];
            seed.Add(
                new ParallelEdge
                {
                    StorageId = 9000 - index * 19,
                    GraphId = FixtureGraphId,
                    Id = original.Id,
                    FromId = original.From,
                    ToId = original.To,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedPagedAsync(
        NativeDatabase database,
        bool reachable,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = FixtureGraphId });

        for (var node = 1; node <= 257; node++)
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                });
        }

        seed.Add(
            new NativeNode
            {
                GraphId = FixtureGraphId,
                Id = 9999,
            });

        for (var index = 0; index < 128; index++)
        {
            // WHY: The two physical sources deliberately reuse locators while their logical edges remain disjoint.
            seed.Add(
                new PageFirstEdge
                {
                    StorageId = 8000 - index * 23,
                    GraphId = FixtureGraphId,
                    FromId = 1,
                    ToId = index + 2,
                });

            seed.Add(
                new PageSecondEdge
                {
                    StorageId = 8000 - index * 23,
                    GraphId = FixtureGraphId,
                    FromId = 1,
                    ToId = index + 130,
                });
        }

        if (reachable)
        {
            seed.Add(
                new PageSecondEdge
                {
                    StorageId = 19000,
                    GraphId = FixtureGraphId,
                    FromId = 257,
                    ToId = 9999,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }
}
