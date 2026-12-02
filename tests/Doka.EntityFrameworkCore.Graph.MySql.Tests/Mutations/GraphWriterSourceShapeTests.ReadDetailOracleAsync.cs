namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    private static async Task<string> ReadDetailOracleAsync(
        WriterReadBasisFixture fixture,
        ShapeProfile profile,
        IEntityType entity,
        WriterReadBasisContext audit,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateShape(fixture, profile);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var store = Store(entity);
        var helper = context.GetService<ISqlGenerationHelper>();

        string Column(
            string name
        ) => helper.DelimitIdentifier(entity.FindProperty(name)!.GetColumnName(store)!);

        await using var command = Command(
            context,
            $$"""
            SELECT {{Column("Enabled")}},{{Column("Version")}},{{Column("Payload")}}
            FROM {{helper.DelimitIdentifier(store.Name, store.Schema)}}
            WHERE {{Column("StorageId")}}=101
            """);

        audit.RecordNative(command, "reader");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        audit.NativeReaderOpened();

        try
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The independent current dependency oracle is absent.");
            }

            return reader.GetBoolean(0)
                + "|"
                + reader
                    .GetInt64(1)
                    .ToString(CultureInfo.InvariantCulture)
                + "|"
                + reader.GetString(2);
        }
        finally
        {
            audit.NativeReaderClosed();
        }
    }

    private static string ViewEntityName(
        string algorithm
    ) => "WriterShape.View." + algorithm;

    private static async Task CreateViewsAsync(
        ShapeContext context,
        CancellationToken cancellationToken
    )
    {
        var entity = context.Model.FindEntityType(ViewEntityName("Physical"))!;
        var table = Store(entity);
        var helper = context.GetService<ISqlGenerationHelper>();
        var columns = string.Join(
            ",",
            entity
                .GetProperties()
                .Select(property => helper.DelimitIdentifier(property.GetColumnName(table)!)));

        foreach (var algorithm in new[] { "MERGE", "TEMPTABLE", "UNDEFINED" })
        {
            var view = context.Model.FindEntityType(ViewEntityName(algorithm))!;
            var sql = $$"""
                CREATE ALGORITHM={{algorithm}} VIEW
                {{helper.DelimitIdentifier(view.GetViewName()!, view.GetViewSchema())}} AS
                SELECT {{columns}}
                FROM {{helper.DelimitIdentifier(table.Name, table.Schema)}}
                """;

            await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        }
    }

    private static async Task<string> ReadViewAlgorithmAsync(
        ShapeContext context,
        WriterReadBasisContext audit,
        string view,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(
            context,
            $$"""
            SHOW CREATE VIEW {{context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(view)}}
            """);

        audit.RecordNative(command, "reader");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        audit.NativeReaderOpened();

        try
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The actual stored view definition is absent.");
            }

            var match = Regex.Match(
                reader.GetString(1),
                @"\bALGORITHM=(MERGE|TEMPTABLE|UNDEFINED)\b",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

            return match.Success
                ? match
                    .Groups[1]
                    .Value
                    .ToUpperInvariant()
                : throw new InvalidOperationException("The stored view has no recognized explicit algorithm.");
        }
        finally
        {
            audit.NativeReaderClosed();
        }
    }

    private static string OptimizerValue(
        string settings,
        string name
    ) => settings
        .Split(',')
        .Single(setting => setting.StartsWith($$"""{{name}}=""", StringComparison.Ordinal))
        [(name.Length + 1)..];

    private static void AssertSession(
        WriterSessionFacts before,
        WriterSessionFacts after
    )
    {
        Assert.False(before.SnapshotIsolation);
        Assert.True(after.InTransaction);
        Assert.Equal("REPEATABLE-READ", after.SessionIsolation);
        Assert.Equal(before.SnapshotIsolation, after.SnapshotIsolation);
        Assert.Equal(before.Autocommit, after.Autocommit);
        Assert.Equal(before.OptimizerSwitch, after.OptimizerSwitch);
        Assert.Equal(before.ConnectionId, after.ConnectionId);
        Assert.Same(before.Connection, after.Connection);
        Assert.Equal(before.ContextRental, after.ContextRental);
        Assert.Equal(before.TransactionId, after.TransactionId);
        Assert.Same(before.NativeTransaction, after.NativeTransaction);
        Assert.Equal(0, after.TrackedEntries);
    }

    private static void AssertProtection(
        ProtectionResult result,
        string table
    )
    {
        Assert.Null(result.WaitError);
        Assert.Null(result.CompletionError);
        Assert.Null(result.RollbackError);
        Assert.Null(result.DisposeError);
        Assert.Equal(1, result.Affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(result.Wait);

        Assert.Equal("LOCK WAIT", wait.WaitingState);
        Assert.Equal("RECORD", wait.Requested.Type);
        Assert.Equal(
            table,
            wait
                .Requested
                .Table[(wait.Requested.Table.LastIndexOf('.') + 1)..]
                .Trim('`', '"'));

        Assert.Equal(
            table,
            wait
                .Blocking
                .Table[(wait.Blocking.Table.LastIndexOf('.') + 1)..]
                .Trim('`', '"'));
    }

    private static void AssertUnprotectedCandidate(
        ProtectionResult result
    )
    {
        // WHY: This exact diagnostic is raised only after the original UPDATE finished before holder release.
        var failure = Assert.IsType<InvalidOperationException>(result.WaitError);

        Assert.Equal("The competing task completed successfully before a native wait proof.", failure.Message);
        Assert.Null(result.Wait);
        Assert.Null(result.CompletionError);
        Assert.Null(result.RollbackError);
        Assert.Null(result.DisposeError);
        Assert.Equal(1, result.Affected);
    }

    private static void AssertPrincipalForeignKeys(
        WriterReadBasisContext context
    )
    {
        var edge = context.Model.FindEntityType(typeof(WriterReadEdge))!;
        var source = edge.FindNavigation(nameof(WriterReadEdge.Source))!.ForeignKey;
        var target = edge.FindNavigation(nameof(WriterReadEdge.Target))!.ForeignKey;

        Assert.Equal(s_expectedStringGraphIdFromStorageId, source.Properties.Select(property => property.Name));
        Assert.Equal(s_expectedStringGraphIdToStorageId, target.Properties.Select(property => property.Name));
        Assert.All(
            new[] { source, target },
            foreignKey => Assert.Equal(
                s_expectedStringGraphIdStorageId,
                foreignKey.PrincipalKey.Properties.Select(property => property.Name)));
    }

    private static void AssertMappedParameters(
        IReadOnlyList<NativeCommandObservation> commands,
        WriterReadBasisContext context,
        bool named
    )
    {
        var expected = WriterReadBasisFixture.NodeParameters(context, 7, s_primaryId, named);
        var command = Assert.Single(
            commands,
            candidate => candidate.Sql.Contains(
                    "LOCK IN SHARE MODE",
                    StringComparison.Ordinal)
                && candidate.Parameters.Any(parameter =>
                    parameter.Name.TrimStart('@') == "graph" && Equals(parameter.Value, 7L)));

        foreach (var parameter in expected)
        {
            var actual = Assert.Single(command.Parameters, item => item.Name.TrimStart('@') == parameter.ParameterName);
            Assert.Equal(parameter.DbType, actual.DbType);
            Assert.Equal(parameter.Size, actual.Size);
            Assert.Equal(parameter.Precision, actual.Precision);
            Assert.Equal(parameter.Scale, actual.Scale);
            Assert.Equal(parameter.Value, actual.Value);
        }
    }

    private static void AssertClean(
        WriterReadBasisFixture fixture,
        DbContext context,
        WriterReadBasisContext audit
    )
    {
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.HostConstructions);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
        Assert.All(fixture.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.DoesNotContain(
            fixture.Probe.Commands,
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|START TRANSACTION|SET)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    private void Evidence(
        string scenario,
        WriterSessionFacts before,
        WriterSessionFacts after,
        object? old,
        object? current,
        Exception? error,
        ProtectionResult protection,
        WriterReadBasisFixture fixture,
        WriterReadBasisContext audit
    )
    {
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    scenario,
                    before.Version,
                    before.SessionIsolation,
                    before.SnapshotIsolation,
                    before.Autocommit,
                    before.OptimizerSwitch,
                    before.ConnectionId,
                    before.ContextRental,
                    before.TransactionId,
                    after.InTransaction,
                    after.TrackedEntries,
                    SameConnection = ReferenceEquals(before.Connection, after.Connection),
                    SameTransaction = ReferenceEquals(before.NativeTransaction, after.NativeTransaction),
                    Old = old,
                    Current = current,
                    Error = ErrorFacts(error),
                    protection.Wait,
                    WaitError = ErrorFacts(protection.WaitError),
                    CompletionError = ErrorFacts(protection.CompletionError),
                    RollbackError = ErrorFacts(protection.RollbackError),
                    protection.Affected,
                    DisposeError = ErrorFacts(protection.DisposeError),
                }));

        foreach (var command in fixture.Probe.Commands.Concat(audit.NativeCommands))
        {
            _output.WriteLine(command.Sql);
            _output.WriteLine(JsonSerializer.Serialize(command.Parameters));
        }
    }

    private static object? ErrorFacts(
        Exception? error
    ) => error is null
        ? null
        : new
        {
            Type = error.GetType()
                .FullName,
            error.Message,
            (error as MySqlException)?.Number,
            (error as MySqlException)?.SqlState,
        };

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record ShapeRead(

        // WHY: The test compares the record by value equality, so StorageId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long StorageId,

        // WHY: The test compares the record by value equality, so GraphId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long GraphId,

        // WHY: The test compares the record by value equality, so PublicId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        Guid PublicId,

        // WHY: The test compares the record by value equality, so Enabled is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        bool Enabled,

        // WHY: The test compares the record by value equality, so Version is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Version,

        // WHY: The test compares the record by value equality, so Payload is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        string Payload
    );

    private sealed record ProtectionResult(
        WriterLockWaitObservation? Wait,
        Exception? WaitError,
        Exception? CompletionError,
        Exception? RollbackError,
        Exception? DisposeError,
        int? Affected
    );

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record OriginalRead(

        // WHY: The test compares the record by value equality, so GraphId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long GraphId,

        // WHY: The test compares the record by value equality, so PublicId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        Guid PublicId,

        // WHY: The test compares the record by value equality, so FromStorageId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long FromStorageId,

        // WHY: The test compares the record by value equality, so ToStorageId is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long ToStorageId
    );

    private enum ShapeProfile { Converted, Tph, Split, Owned, Tpt, Tpc, Views }

    /// <summary>Keeps only the specialist's immutable mapping topology in its EF model cache key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ShapeModelCacheKeyFactory : IModelCacheKeyFactory
    {
        /// <inheritdoc />
        public object Create(
            DbContext context,
            bool designTime
        ) => context is ShapeContext shape
            ? (context.GetType(), shape.Profile, designTime)
            : (context.GetType(), designTime);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConvertedNode : INativeHostEntity
    {
        public long StorageId { get; set; }
        public long TenantId { get; set; }
        public long GraphId { get; set; }
        public Guid PublicId { get; set; }
        public bool Enabled { get; set; }
        public bool Deleted { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConvertedEdge
    {
        public long StorageId { get; set; }
        public long TenantId { get; set; }
        public long GraphId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private class HierarchyNode : INativeHostEntity
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public Guid PublicId { get; set; }
        public long TenantId { get; set; }
        public bool Enabled { get; set; }
        public bool Deleted { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
    }
}
