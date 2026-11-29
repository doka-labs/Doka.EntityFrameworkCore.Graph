namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphUnsignedWorksetIdentityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphUnsignedWorksetIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> Routes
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

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task CanReachAsync_UnsignedByteIdentity_ReachesTheUpperDomainThroughQualifiedNativeWorksets(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var probe = new TemporaryColumnProbe();
        await using var context = database.CreateContext(interceptor: probe);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = await ReadColumnAsync(context, "UnsignedNodes", "Id", cancellationToken);
        var workspace = installed
            ? await ReadColumnAsync(context, "UnsignedWorkNext", "K0", cancellationToken)
            : null;

        var graph = context
            .Graph<UnsignedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 });

        using var observation = database.Probe.Observe();

        // Act
        var reachable = await graph.CanReachAsync(1, byte.MaxValue, cancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal("tinyint", source.DataType);
        Assert.Contains("unsigned", source.ColumnType, StringComparison.OrdinalIgnoreCase);

        if (installed)
        {
            Assert.NotNull(workspace);
            Assert.Equal("tinyint", workspace.DataType);
            Assert.Contains("unsigned", workspace.ColumnType, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(probe.ColumnTypes);
            Assert.Contains(
                database.Probe.Commands,
                command =>
                    command.Sql.Contains("UnsignedWork", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(3, probe.ColumnTypes.Count);
            Assert.All(
                probe.ColumnTypes,
                type =>
                {
                    Assert.StartsWith("tinyint", type, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("unsigned", type, StringComparison.OrdinalIgnoreCase);
                });
        }

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_InstalledSignednessDrift_RejectsBeforeClaimingAnUnsignedWorksetOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE `UnsignedWorkNext` MODIFY COLUMN `K0` tinyint NOT NULL",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = await ReadColumnAsync(context, "UnsignedNodes", "Id", cancellationToken);
        var drifted = await ReadColumnAsync(context, "UnsignedWorkNext", "K0", cancellationToken);
        var graph = context
            .Graph<UnsignedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 });

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => graph.CanReachAsync(1, byte.MaxValue, cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal("tinyint", source.DataType);
        Assert.Equal("tinyint", drifted.DataType);
        Assert.Contains("unsigned", source.ColumnType, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unsigned", drifted.ColumnType, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.StartsWith("INSERT INTO `UnsignedWorkOwner`", StringComparison.OrdinalIgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [InlineData(nameof(WidthRow.UnsignedByte), "tinyint unsigned", 1L)]
    [InlineData(nameof(WidthRow.UnsignedShort), "smallint unsigned", 2L)]
    [InlineData(nameof(WidthRow.UnsignedInt), "int unsigned", 4L)]
    [InlineData(nameof(WidthRow.UnsignedLong), "bigint unsigned", 8L)]
    [InlineData(nameof(WidthRow.SignedByte), "tinyint", 1L)]
    [InlineData(nameof(WidthRow.SignedShort), "smallint", 2L)]
    [InlineData(nameof(WidthRow.SignedInt), "int", 4L)]
    [InlineData(nameof(WidthRow.SignedLong), "bigint", 8L)]
    public void FullWidth_CompleteNativeIntegerWidth_UsesTheActualPinnedSignedOrUnsignedPropertyMapping(
        string propertyName,
        string nativeType,
        long expectedWidth
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=UnsignedWidths;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new OfflineConnectionGuard())
            .Options;

        using var context = new NativeContext(options)
        {
            Configuration = model => model
                .Entity<WidthRow>()
                .ToTable("UnsignedWidths")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id),
            EngineVersion = new Version(12, 3, 3),
        };

        var property = context.Model.FindEntityType(typeof(WidthRow))!.FindProperty(propertyName)!;
        var mapping = property.GetRelationalTypeMapping();

        // Act
        var width = MySqlGraphIdentityFacts.FullWidth(
            [property],
            context.GetService<IRelationalTypeMappingSource>());

        // Assert
        Assert.Equal(nativeType, mapping.StoreTypeNameBase);
        Assert.Equal(expectedWidth, width);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    private static void Configure(
        ModelBuilder model,
        bool installed
    )
    {
        model
            .Entity<UnsignedScope>()
            .ToTable("UnsignedScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<UnsignedScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<UnsignedNode>()
            .ToTable("UnsignedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<UnsignedEdge>()
            .ToTable("UnsignedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.From,
                row.To,
            });

        model.HasGraph<UnsignedGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<UnsignedScope>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<UnsignedNode>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<UnsignedEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(value => value.From)
                .HasTarget(value => value.To));

            if (installed)
            {
                graph.UseInstalledWorksets("UnsignedWork");
            }
        });
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        context.Add(new UnsignedScope { Id = 7 });
        context.AddRange(
            new UnsignedNode
            {
                GraphId = 7,
                Id = 1,
            },
            new UnsignedNode
            {
                GraphId = 7,
                Id = 2,
            },
            new UnsignedNode
            {
                GraphId = 7,
                Id = byte.MaxValue,
            });

        context.AddRange(
            new UnsignedEdge
            {
                GraphId = 7,
                From = 1,
                To = 2,
            },
            new UnsignedEdge
            {
                GraphId = 7,
                From = 2,
                To = byte.MaxValue,
            });

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task<ColumnFacts> ReadColumnAsync(
        NativeContext context,
        string table,
        string column,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT DATA_TYPE, COLUMN_TYPE
        FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME=@table AND COLUMN_NAME=@column
        """;

        command.Parameters.Add(new MySqlParameter("@table", table));
        command.Parameters.Add(new MySqlParameter("@column", column));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The independent native column oracle returned no row.");
        }

        return new ColumnFacts(reader.GetString(0), reader.GetString(1));
    }

    /// <summary>Inspects the actual temporary column before the owning graph operation drops its tables.</summary>
    private sealed class TemporaryColumnProbe : DbCommandInterceptor
    {
        internal List<string> ColumnTypes { get; } = [];

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            const string prefix = "CREATE TEMPORARY TABLE ";

            if (!command.CommandText.StartsWith(prefix, StringComparison.Ordinal))
            {
                return result;
            }

            var boundary = command.CommandText.IndexOf(" (", prefix.Length, StringComparison.Ordinal);

            if (boundary < 0)
            {
                throw new InvalidOperationException("The temporary-table observation has no delimited address.");
            }

            // WHY: Temporary tables are absent from information_schema.COLUMNS. Observe the actual
            // created address on its same native session, rather than infer its type from the DDL text.
            await using var oracle = command.Connection!.CreateCommand();
            oracle.Transaction = command.Transaction;
            oracle.CommandText = $$"""
                SHOW FULL COLUMNS
                FROM {{command.CommandText[prefix.Length..boundary]}} LIKE 'K0'
                """;

            await using var reader = await oracle.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The actual temporary node-key column is missing.");
            }

            ColumnTypes.Add(reader.GetString(reader.GetOrdinal("Type")));

            return result;
        }
    }

    private sealed record ColumnFacts(
        string DataType,
        string ColumnType
    );

    /// <summary>Rejects accidental network IO in the actual native-metadata width controls.</summary>
    private sealed class OfflineConnectionGuard : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        ) => throw new InvalidOperationException("The native width metadata control attempted database IO.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("The native width metadata control attempted database IO.");
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnsignedGraph : GraphAccess<long, byte>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnsignedScope : INativeHostEntity
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnsignedNode : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnsignedEdge : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte From { get; set; }
        public byte To { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WidthRow
    {
        public long Id { get; set; }
        public byte UnsignedByte { get; set; }
        public ushort UnsignedShort { get; set; }
        public uint UnsignedInt { get; set; }
        public ulong UnsignedLong { get; set; }
        public sbyte SignedByte { get; set; }
        public short SignedShort { get; set; }
        public int SignedInt { get; set; }
        public long SignedLong { get; set; }
    }
}
