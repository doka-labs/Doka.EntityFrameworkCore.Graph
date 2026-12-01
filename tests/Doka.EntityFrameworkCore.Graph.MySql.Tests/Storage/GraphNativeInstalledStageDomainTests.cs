namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires actual migrated domains and original claim/cleanup receipts for installed stages.</summary>
public sealed partial class GraphNativeInstalledStageDomainTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeInstalledStageDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Includes each native value family with a distinct copied-domain or default path.</summary>
    public static TheoryData<string, string> SourceProfiles => Cases(["varchar", "enum", "binary", "timestamp"]);

    /// <summary>Corrupts actual owned schema before the host transaction, without disabling native checks.</summary>
    public static TheoryData<string, string> Drifts => Cases(
    [
        "length", "collation", "nullable", "default", "computed", "auto", "primary", "drop-index",
        "prefix-index", "unique-index", "ignored-index", "drop-fk", "fk-rule",
    ]);

    /// <summary>Uses the actual native ownership and cleanup producers under adversarial callbacks.</summary>
    public static TheoryData<string, string> Schedules => Cases(
        ["forge-result", "suppress-claim", "throw-claim", "mutate-input", "suppress-owner-delete", "primary-cleanup"]);

    private static TheoryData<string, string> Cases(
        string[] modes
    )
    {
        var cases = new TheoryData<string, string>();
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

    private static async Task DescribeProducerFactsAsync(
        NativeContext context,
        GraphInstalledObservedLayout storage,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT TABLE_NAME,COLUMN_NAME,COLUMN_DEFAULT,EXTRA,EXTRA IS NULL,HEX(EXTRA),GENERATION_EXPRESSION,
        GENERATION_EXPRESSION IS NULL FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME IN (@rows,@owner) ORDER BY TABLE_NAME,ORDINAL_POSITION
        """;

        foreach (var pair in new[]
            {
                (Name: "@rows", Value: storage.Rows.GetTableName()),
                (Name: "@owner", Value: storage.Owner.GetTableName()),
            })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = pair.Name;
            parameter.DbType = DbType.String;
            parameter.Value = pair.Value;
            command.Parameters.Add(parameter);
        }

        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));

        while (await native.ReadAsync(cancellationToken))
        {
            TestContext.Current.TestOutputHelper?.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        table = native.GetString(0),
                        column = native.GetString(1),
                        nativeDefault = MySqlTestSessionFacts.DescribeCell(native, 2),
                        extra = MySqlTestSessionFacts.DescribeCell(native, 3),
                        extraIsSqlNull = native.GetBoolean(4),
                        extraHex = native.IsDBNull(5)
                            ? null
                            : native.GetString(5),
                        generation = MySqlTestSessionFacts.DescribeCell(native, 6),
                        generationIsSqlNull = native.GetBoolean(7),
                    }));
        }
    }

    private static ReadOnlyCollection<Exception> Flatten(
        Exception? failure
    ) => failure switch
    {
        null => [],
        AggregateException aggregate => aggregate.Flatten()
            .InnerExceptions,
        _ => [failure],
    };

    private static async Task SeedOwnerAsync(
        NativeContext context,
        GraphInstalledObservedLayout storage,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        var store = StoreObjectIdentifier.Table(storage.Owner.GetTableName()!, storage.Owner.GetSchema());
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            INSERT INTO {{Address(context, storage.Owner)}} ({{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(
                        storage.OwnerOperationId.GetColumnName(store)!)
            }}) VALUES (@op)
            """;

        command.Parameters.Add(
            storage
                .OwnerOperationId
                .GetRelationalTypeMapping()
                .CreateParameter(command, "@op", operationId));

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static GraphObservedRelationLayout Layout(
        GraphBinding binding
    )
    {
        var dependent = binding.Descriptor.Sources.Single(source => source.SourceKey is not null);

        return GraphWorksetDescriptor.ObservedLayout(binding.Descriptor, dependent, dependent.SourceKey!);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphObservedRelationLayout layout,
        MySqlGraphPhysicalSource.Range range,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
            frame,
            observation,
            binding,
            layout.Source,
            range.RequireLocator(frame, layout.Source.Metadata),
            layout
                .Fields
                .Select(field => field.Origin)
                .ToArray(),
            cancellationToken);
    }

    private static string Address(
        NativeContext context,
        IEntityType metadata
    ) => context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(metadata.GetTableName()!, metadata.GetSchema());

    private static async Task<long> CountAsync(
        NativeContext context,
        IEntityType metadata,
        IProperty operation,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        var store = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $$"""
            SELECT COUNT(*) FROM {{Address(context, metadata)}} WHERE {{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(operation.GetColumnName(store)!)
            }}=@op
            """;

        command.Parameters.Add(
            operation
                .GetRelationalTypeMapping()
                .CreateParameter(command, "@op", operationId));

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static Type GraphType(
        string profile
    ) => profile switch
    {
        "binary" => typeof(InstalledStageGraph<byte[]>),
        "timestamp" => typeof(InstalledStageGraph<DateTime>),
        _ => typeof(InstalledStageGraph<string>),
    };

    private static void Configure(
        ModelBuilder model,
        string profile
    )
    {
        if (profile is "binary")
        {
            Configure<byte[]>(model, "varbinary(16)");
        }
        else if (profile is "timestamp")
        {
            Configure<DateTime>(model, "timestamp(6)");
        }
        else
        {
            Configure<string>(
                model,
                profile is "enum"
                    ? "enum('a','\u00e9','z')"
                    : "varchar(32)");
        }
    }

    private static void Configure<TKey>(
        ModelBuilder model,
        string columnType
    )
        where TKey : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        model
            .Entity<InstalledNode<TKey>>()
            .ToTable("InstalledStageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InstalledNode<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InstalledNode<TKey>>()
            .Property(row => row.Value)
            .HasColumnType(columnType)
            .IsRequired();

        model
            .Entity<InstalledEdge<TKey>>()
            .ToTable("InstalledStageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InstalledEdge<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InstalledEdge<TKey>>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<InstalledEdge<TKey>>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<InstalledStageGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("stage.installed.domains")
                .IsDirected()
                .FixedInstance(7L)
                .UseInstalledWorksets("ObservedStage");

            graph.HostNodes<InstalledNode<TKey>>(source => source.HasNodeKey(row => row.Value));
            graph.Edges<InstalledEdge<TKey>>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    /// <summary>Declares an actual installed principal purpose with its original canonical value type.</summary>
    public sealed class InstalledStageGraph<TKey> : GraphAccess<long, TKey>
        where TKey : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InstalledNode<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public required TKey Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InstalledEdge<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public required InstalledNode<TKey> From { get; set; }
        public required InstalledNode<TKey> To { get; set; }
    }
}
