namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    /// <summary>Pairs each real selected server with one bounded ownership schedule.</summary>
    public static TheoryData<string, string> OwnershipSchedules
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
                foreach (var schedule in new[]
                    {
                        "original",
                        "wrapper",
                        "forged-value",
                        "forged-ordinal",
                        "redirect",
                        "cancel",
                        "suppress",
                        "close",
                        "dispose",
                        "body-close-dispose",
                        "replace",
                    })
                {
                    result.Add(target.Alias, schedule);
                }
            }

            return result;
        }
    }

    /// <summary>Runs the independent mutable binary point-template counter once per selected server.</summary>
    public static TheoryData<string> NativeTargets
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

    /// <summary>Revokes one real native input page before or after the exact scratch dispatch.</summary>
    public static TheoryData<string, string> WorkspaceInputSchedules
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
                foreach (var schedule in new[]
                    {
                        "current",
                        "initialized-release",
                        "executing-release",
                        "executed-release",
                        "executed-throw-release",
                        "completed-release",
                    })
                {
                    result.Add(target.Alias, schedule);
                }
            }

            return result;
        }
    }

    /// <summary>Runs as an EF client projection after the genuine native value has been read.</summary>
    public static long ReadBody(
        long value
    )
    {
        var fault = s_bodyFault.Value ?? throw new InvalidOperationException("The body-failure fixture is absent.");
        fault.BodyValue = value;

        throw fault.Primary;
    }

    private static void AssertFailure(
        string schedule,
        Exception? failure,
        ReaderFault fault,
        MySqlGraphMutationBoundary boundary,
        CancellationToken operationCancellationToken
    )
    {
        switch (schedule)
        {
            case "redirect":
                Assert.Equal(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    Assert.IsType<GraphMutationRejectedException>(failure)
                        .Reason);

                Assert.Empty(boundary.CleanupFailures);

                break;
            case "cancel":
                Assert.Equal(
                    operationCancellationToken,
                    Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                        .CancellationToken);

                Assert.Empty(boundary.CleanupFailures);

                break;
            case "suppress":
                Assert.Equal(
                    GraphQueryFailureReason.QualificationUndetermined,
                    Assert.IsType<GraphQueryException>(failure)
                        .Reason);

                Assert.Empty(boundary.CleanupFailures);

                break;
            case "close":
                Assert.Same(fault.CloseFailure, failure);
                Assert.Empty(boundary.CleanupFailures);

                break;
            case "dispose":
                Assert.Same(fault.DisposeFailure, failure);
                Assert.Empty(boundary.CleanupFailures);

                break;
            case "body-close-dispose":
                Assert.Equal(11L, fault.BodyValue);
                Assert.Same(fault.Primary, failure);
                Assert.Collection(
                    boundary.CleanupFailures,
                    value => Assert.Same(fault.CloseFailure, value),
                    value => Assert.Same(fault.DisposeFailure, value));

                break;
            default:
                throw new InvalidOperationException("Unknown typed ownership failure schedule.");
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool longLocator = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            longLocator
                ? ConfigureLong
                : Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `TypedReaderGraphs` (`Id`) VALUES (7)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """INSERT INTO `TypedReaderNodes` (`Id`, `GraphId`) VALUES (1, 7), (2, 7), (3, 7)""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `TypedReaderEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`) VALUES{{
                    (longLocator
                        ? " (1, 7, 11, 1, 2, 0), (2, 7, 12, 2, 3, 0)"
                        : " (X'01', 7, 11, 1, 2, 0), (X'02', 7, 12, 2, 3, 0)")
                }}
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void ConfigureLong(
        ModelBuilder model
    )
    {
        model
            .Entity<TypedReaderInstance>()
            .ToTable("TypedReaderGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderInstance>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderNode>()
            .ToTable("TypedReaderNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderNode>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderLongEdge>()
            .ToTable("TypedReaderEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Storage);

        model
            .Entity<TypedReaderLongEdge>()
            .Property(value => value.Storage)
            .ValueGeneratedNever();

        model.HasGraph<TypedReaderLongGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<TypedReaderInstance>(source => source.HasGraphKey(value => value.Id));
            graph.Nodes<TypedReaderNode>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<TypedReaderLongEdge>(source =>
            {
                source
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.From)
                    .HasTarget(value => value.To);

                source.Costs(GraphCosts.Int64("native"), cost => cost.Read(value => value.Cost));
            });
        });
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<TypedReaderInstance>()
            .ToTable("TypedReaderGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderInstance>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderNode>()
            .ToTable("TypedReaderNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<TypedReaderNode>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        model
            .Entity<TypedReaderEdge>()
            .ToTable("TypedReaderEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Storage);

        model
            .Entity<TypedReaderEdge>()
            .Property(value => value.Storage)
            .HasColumnType("varbinary(16)")
            .HasMaxLength(16)
            .ValueGeneratedNever();

        model.HasGraph<TypedReaderGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<TypedReaderInstance>(source => source.HasGraphKey(value => value.Id));
            graph.Nodes<TypedReaderNode>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<TypedReaderEdge>(source =>
            {
                source
                    .HasGraphKey(value => value.GraphId)
                    .HasEdgeKey(value => value.Id)
                    .HasSource(value => value.From)
                    .HasTarget(value => value.To);

                source.Costs(GraphCosts.Int64("native"), cost => cost.Read(value => value.Cost));
            });
        });
    }

    private static async Task<(long Rows, long Sum)> ReadWorkspaceInputsAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""SELECT COUNT(*), COALESCE(SUM(`Value`), 0) FROM `{{name}}`""";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        var result = (Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
            Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture));

        Assert.False(await reader.ReadAsync(cancellationToken));
        Assert.False(await reader.NextResultAsync(cancellationToken));

        return result;
    }

    private static async Task<int> ScalarAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = "SELECT 1";

        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private sealed class SourceDependencyFault : DbCommandInterceptor
    {
        internal Action? OnRead { get; set; }
        internal int ExecutedCount { get; private set; }
        internal MySqlDataReader? Reader { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (OnRead is { } callback
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`TypedReaderEdges`", StringComparison.Ordinal))
            {
                OnRead = null;
                ExecutedCount++;
                Reader = Assert.IsType<MySqlDataReader>(result);
                callback();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Uses original graph identity independently of its native binary physical locator.</summary>
    public sealed class TypedReaderGraph : GraphAccess<long, long, long>;

    /// <summary>Uses the independently proven ordinary long primary-key carrier.</summary>
    public sealed class TypedReaderLongGraph : GraphAccess<long, long, long>;
}
