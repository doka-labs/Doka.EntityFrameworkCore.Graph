namespace Doka.Graph.Providers.Tests;

/// <summary>Checks that structural mutations do not read unrelated large Host payload columns.</summary>
public sealed class ProviderPayloadProjectionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPayloadProjectionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Observes actual native result layouts and independently verifies retained Host payload bytes.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task EnsureAsync_OrdinaryStructuralMutations_LeaveLargeUnselectedHostPayloadsUnread(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var recorder = new PayloadReaderRecorder();
        await using var host = database.CreateContext<PayloadContext>(options => new PayloadContext(
            new DbContextOptionsBuilder<PayloadContext>(options).AddInterceptors(recorder)
                .Options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        var payload = LargePayload();
        AddPayloadRows(host, payload);
        await ProviderExplicitKeys.SaveAsync<PayloadEdge>(
            host,
            () => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken),
            cancellationToken);

        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<PayloadGraph>()
            .InGraph(1L)
            .Structural();

        var writer = graph.Mutations();
        var reads = new PayloadReadGuard();
        var previous = PayloadReadGuard.Current.Value;
        PayloadReadGuard.Current.Value = reads;

        try
        {
            // WHY: An explicit EF projection proves that this actual model invokes the converter;
            // the following Graph operations then reject any accidental payload materialization.
            var control = await host
                .Edges
                .Where(row => row.Id == 11)
                .Select(row => row.Payload)
                .SingleAsync(cancellationToken);

            var controlReads = reads.Count;
            reads.ResetAndReject();
            recorder.Armed = true;

            // Act
            var existingNode = await writer
                .Node(1)
                .EnsureAsync(cancellationToken);

            var existingEdge = await writer.AddNamedEdgeAsync(11L, new EdgeInput<long>(1, 2), cancellationToken);
            var removedEdge = await writer
                .Edge(12L)
                .RemoveAsync(cancellationToken);

            var removedNode = await writer
                .Node(3)
                .RemoveAsync(cancellationToken);

            recorder.Armed = false;
            var observations = recorder.Reads.ToArray();
            var quotedPayload = host
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier("HostPayload");

            var retainedNodePayload = await ReadNativePayloadAsync(host, "PayloadNodes", 1, cancellationToken);
            var retainedEdgePayload = await ReadNativePayloadAsync(host, "PayloadEdges", 11, cancellationToken);
            var retainedNodeCount = await host.Nodes.LongCountAsync(cancellationToken);
            var retainedEdgeCount = await host.Edges.LongCountAsync(cancellationToken);

            // Assert
            Assert.Equal(1, controlReads);
            Assert.Equal(payload, control);
            Assert.Equal(GraphAddOutcome.AlreadyPresent, existingNode.Outcome);
            Assert.Equal(GraphAddOutcome.AlreadyPresent, existingEdge.Outcome);
            Assert.Equal(GraphRemoveOutcome.Removed, removedEdge.Outcome);
            Assert.Equal(GraphRemoveOutcome.Removed, removedNode.Outcome);
            Assert.NotEmpty(observations);
            Assert.Contains(observations, read => read.Sql.Contains("PayloadNodes", StringComparison.Ordinal));
            Assert.Contains(observations, read => read.Sql.Contains("PayloadEdges", StringComparison.Ordinal));
            AssertPayloadColumnsUnread(observations, quotedPayload);
            Assert.Equal(0, reads.Count);
            Assert.Equal(payload, retainedNodePayload);
            Assert.Equal(payload, retainedEdgePayload);
            Assert.Equal(2L, retainedNodeCount);
            Assert.Equal(1L, retainedEdgeCount);
            Assert.Empty(host.ChangeTracker.Entries());
            Assert.Same(transaction, host.Database.CurrentTransaction);
        }
        finally
        {
            recorder.Armed = false;
            PayloadReadGuard.Current.Value = previous;
        }
    }

    private static byte[] LargePayload()
    {
        var payload = new byte[1024 * 1024];

        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index % 251);
        }

        return payload;
    }

    /// <summary>Adds a two-edge chain whose every Host row carries the same large payload.</summary>
    private static void AddPayloadRows(
        PayloadContext host,
        byte[] payload
    )
    {
        host.Nodes.AddRange(
            new PayloadNode
            {
                Id = 1,
                Payload = payload,
            },
            new PayloadNode
            {
                Id = 2,
                Payload = payload,
            },
            new PayloadNode
            {
                Id = 3,
                Payload = payload,
            });

        host.Edges.AddRange(
            new PayloadEdge
            {
                Id = 11,
                Source = 1,
                Target = 2,
                Payload = payload,
            },
            new PayloadEdge
            {
                Id = 12,
                Source = 2,
                Target = 3,
                Payload = payload,
            });
    }

    private static void AssertPayloadColumnsUnread(
        PayloadRead[] observations,
        string quotedPayload
    ) => Assert.All(
        observations,
        read =>
        {
            Assert.True(read.NativeReader);
            Assert.False(read.Sql.Contains(quotedPayload, StringComparison.Ordinal), read.Sql);
            Assert.DoesNotContain(
                read.Fields,
                field => string.Equals(field, "HostPayload", StringComparison.OrdinalIgnoreCase));
        });

    /// <summary>
    /// Reads the retained bytes through the actual native reader, without invoking the EF payload converter.
    /// </summary>
    private static async Task<byte[]> ReadNativePayloadAsync(
        DbContext context,
        string table,
        long id,
        CancellationToken cancellationToken
    )
    {
        var sql = context.GetService<ISqlGenerationHelper>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var transaction = context.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The native oracle requires its actual Host transaction.");

        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = $$"""
            SELECT {{sql.DelimitIdentifier("HostPayload")}}
            FROM {{sql.DelimitIdentifier(table)}}
            WHERE {{sql.DelimitIdentifier("Id")}} = @id
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@id";
        parameter.DbType = DbType.Int64;
        parameter.Value = id;
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The retained fixture payload row is missing.");
        }

        var bytes = reader.GetFieldValue<byte[]>(0);

        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The fixture's primary key returned more than one payload.");
        }

        return bytes;
    }

    private sealed class PayloadContext : DbContext
    {
        public PayloadContext(
            DbContextOptions<PayloadContext> options
        ) : base(options) { }

        internal DbSet<PayloadNode> Nodes => Set<PayloadNode>();
        internal DbSet<PayloadEdge> Edges => Set<PayloadEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var converter = new ValueConverter<byte[], byte[]>(value => value, value => PayloadReadGuard.Decode(value));
            var nodes = model.Entity<PayloadNode>();
            nodes
                .ToTable("PayloadNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Payload)
                .HasColumnName("HostPayload")
                .HasConversion(converter);

            var edges = model.Entity<PayloadEdge>();
            edges
                .ToTable("PayloadEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Payload)
                .HasColumnName("HostPayload")
                .HasConversion(converter);

            model.HasGraph<PayloadGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.payload-projection")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<PayloadNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<PayloadEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PayloadGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PayloadNode
    {
        public long Id { get; set; }
        public byte[] Payload { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PayloadEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public byte[] Payload { get; set; } = [];
    }

    private sealed class PayloadReadGuard
    {
        // WHY: The static model callback that reads this probe is shared by every test in the process and
        // receives no test context; AsyncLocal scopes the probe to the current test's asynchronous flow.
        internal static readonly AsyncLocal<PayloadReadGuard?> Current = new();
        private int _count;
        private bool _reject;
        internal int Count => Volatile.Read(ref _count);

        internal void ResetAndReject()
        {
            Interlocked.Exchange(ref _count, 0);
            _reject = true;
        }

        internal static byte[] Decode(
            byte[] value
        )
        {
            if (Current.Value is { } owner)
            {
                Interlocked.Increment(ref owner._count);

                if (owner._reject)
                {
                    throw new InvalidOperationException("Graph mutation materialized unrelated Host payload.");
                }
            }

            return value;
        }
    }

    /// <summary>Records genuine provider result metadata without consuming or replacing a native row.</summary>
    private sealed class PayloadReaderRecorder : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal List<PayloadRead> Reads { get; } = [];

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result
        )
        {
            Observe(command, result);

            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            Observe(command, result);

            return new ValueTask<DbDataReader>(result);
        }

        private void Observe(
            DbCommand command,
            DbDataReader reader
        )
        {
            if (!Armed
                || (!command.CommandText.Contains("PayloadNodes", StringComparison.Ordinal)
                    && !command.CommandText.Contains("PayloadEdges", StringComparison.Ordinal)))
            {
                return;
            }

            var fields = new string[reader.FieldCount];

            for (var index = 0; index < fields.Length; index++)
            {
                fields[index] = reader.GetName(index);
            }

            var native = reader is SqliteDataReader or NpgsqlDataReader or SqlDataReader;
            Reads.Add(new PayloadRead(command.CommandText, fields, native));
        }
    }

    private sealed record PayloadRead(
        string Sql,
        string[] Fields,
        bool NativeReader
    );
}
