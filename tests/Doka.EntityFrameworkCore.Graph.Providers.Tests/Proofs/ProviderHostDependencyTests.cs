namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies old membership and keys when only declared Host dependencies are tracked.</summary>
public sealed partial class ProviderHostDependencyTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostDependencyTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static async Task InitializeAsync(
        DependencyContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var maintenance = host
            .Graph<DependencyGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance();

        // WHY: This is preexisting Host data. Initialize the physical rows before establishing
        // Graph's baseline; tracking both table-sharing aliases would test a different write plan.
        await InsertAsync(
            host,
            new DependencyPrincipal
            {
                StorageId = 1,
                CanonicalId = 101,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyPrincipal
            {
                StorageId = 2,
                CanonicalId = 202,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyPrincipal
            {
                StorageId = 3,
                CanonicalId = 303,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyRule
            {
                Id = 11,
                NodeStorageId = 1,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyRule
            {
                Id = 22,
                NodeStorageId = 2,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyRule
            {
                Id = 33,
                NodeStorageId = 3,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyEdge
            {
                Id = 11,
                FromStorageId = 1,
                ToStorageId = 2,
            },
            cancellationToken);

        await maintenance.RebuildAsync(cancellationToken);
        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async Task InsertAsync<TEntity>(
        DependencyContext host,
        TEntity row,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var metadata = host.Model.FindEntityType(typeof(TEntity))!;
        var table = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var sql = host.GetService<ISqlGenerationHelper>();
        var properties = metadata
            .GetProperties()
            .ToArray();

        var columns = properties.Select(property => sql.DelimitIdentifier(property.GetColumnName(table)!));
        var parameters = new string[properties.Length];
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        for (var index = 0; index < properties.Length; index++)
        {
            var property = properties[index];
            var name = "value" + index.ToString(CultureInfo.InvariantCulture);
            parameters[index] = sql.GenerateParameterName(name);
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        property
                            .GetGetter()
                            .GetClrValue(row),
                        property.IsNullable));
        }

        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier(table.Name, table.Schema)}} ({{string.Join(", ", columns)}})
            VALUES ({{string.Join(", ", parameters)}})
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LabelValue> NodeData { get; } = new("dependency.node-label");
        internal static GraphData<LabelValue> EdgeData { get; } = new("dependency.edge-label");
    }

    private sealed record LabelValue(string Value);

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record EndpointChange(

        // WHY: The test compares the record by value equality, so Kind is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        GraphDirectEdgeChangeKind Kind,

        // WHY: The test compares the record by value equality, so Source is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Source,

        // WHY: The test compares the record by value equality, so Target is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Target
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyNode
    {
        public long StorageId { get; set; }
        public long ScopeId { get; set; } = 1;
        public long CanonicalId { get; set; }
        public string Label { get; set; } = "node";
        public ICollection<DependencyRule> Rules { get; } = [];
        public DependencyPrincipal Principal { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyPrincipal
    {
        public long StorageId { get; set; }
        public long ScopeId { get; set; } = 1;
        public long CanonicalId { get; set; }
        public string Label { get; set; } = "node";
        public DependencyNode Graph { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyRule
    {
        public long Id { get; set; }
        public long ScopeId { get; set; } = 1;
        public long NodeStorageId { get; set; }
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyEdge
    {
        public long Id { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public string Label { get; set; } = "original";
        public DependencyNode From { get; set; } = null!;
        public DependencyNode To { get; set; } = null!;
    }
}
