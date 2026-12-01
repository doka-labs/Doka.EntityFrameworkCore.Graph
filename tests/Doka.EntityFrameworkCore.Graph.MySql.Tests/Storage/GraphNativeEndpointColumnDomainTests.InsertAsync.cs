namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeEndpointColumnDomainTests
{
    private static async Task<NativeParameterObservation?> InsertAsync(
        NativeContext context,
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        IProperty? observed = null
    )
    {
        var store = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var helper = context.GetService<ISqlGenerationHelper>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        List<string> columns = [];
        List<string> names = [];
        DbParameter? original = null;
        foreach (var (property, value) in values)
        {
            var name = $$"""@value{{names.Count.ToString(CultureInfo.InvariantCulture)}}""";
            columns.Add(helper.DelimitIdentifier(property.GetColumnName(store)!));
            names.Add(name);
            var parameter = property
                .GetRelationalTypeMapping()
                .CreateParameter(
                    command,
                    name,
                    value,
                    property.IsNullable);

            command.Parameters.Add(parameter);
            if (ReferenceEquals(property, observed))
            {
                original = parameter;
            }
        }

        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(store.Name, store.Schema)}} ({{string.Join(',', columns)}})
            VALUES ({{string.Join(',', names)}})
            """;

        await command.PrepareAsync(cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken);

        return original is null
            ? null
            : ObserveParameter(original);
    }

    private static NativeParameterObservation ObserveParameter(
        DbParameter parameter
    ) => new(
        parameter.ParameterName,
        parameter.DbType,
        Assert
            .IsType<MySqlParameter>(parameter)
            .MySqlDbType
            .ToString(),
        parameter.Size,
        parameter.Precision,
        parameter.Scale,
        parameter.Value);

    private static bool SameParameter(
        NativeParameterObservation original,
        NativeParameterObservation actual
    ) => original.DbType == actual.DbType
        && original.NativeType == actual.NativeType
        && original.Size == actual.Size
        && original.Precision == actual.Precision
        && original.Scale == actual.Scale
        && MySqlGraphNativeParameter.SameNativeValue(original.Value, actual.Value);

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadSourceAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphSourceDescriptor source,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                source,
                range.RequireLocator(frame, source.Metadata),
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ReadPrivateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Range range,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeMetadataObservation(
            range,
            binding.Source.Metadata,
            cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                definition,
                binding,
                range,
                properties,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsColumns(
        string sql
    ) => sql.Contains(
        "INNER JOIN information_schema.COLUMNS AS c",
        StringComparison.Ordinal);

    private static void Configure(
        ModelBuilder model,
        string domain
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        if (domain is "varchar")
        {
            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringNode>()
                .ToTable("DomainStringNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringNode>()
                .Property(row => row.Id)
                .HasMaxLength(128);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .ToTable("DomainStringEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .Property(row => row.From)
                .HasMaxLength(32)
                .IsRequired();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.StringEdge>()
                .Property(row => row.To)
                .HasMaxLength(64)
                .IsRequired();

            model.HasGraph<GraphPrivateProofEndpointDomainTests.StringGraph>(graph =>
            {
                graph
                    .IsUndirected()
                    .FixedInstance(7L);

                graph.HostNodes<GraphPrivateProofEndpointDomainTests.StringNode>(node =>
                    node.HasNodeKey(row => row.Id));

                graph.Edges<GraphPrivateProofEndpointDomainTests.StringEdge>(edge =>
                    edge
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To)
                        .WhereSource(row => row.Id > 0)
                        .PrivateProofs(proof => proof
                            .Version()
                            .ToTable("DomainStringProofs")));
            });
        }
        else
        {
            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalNode>()
                .ToTable("DomainDecimalNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalNode>()
                .Property(row => row.Id)
                .HasPrecision(10, 3)
                .ValueGeneratedNever();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .ToTable("DomainDecimalEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .Property(row => row.From)
                .HasPrecision(10, 2);

            model
                .Entity<GraphPrivateProofEndpointDomainTests.DecimalEdge>()
                .Property(row => row.To)
                .HasPrecision(10, 3);

            model.HasGraph<GraphPrivateProofEndpointDomainTests.DecimalGraph>(graph =>
            {
                graph
                    .IsUndirected()
                    .FixedInstance(7L);

                graph.HostNodes<GraphPrivateProofEndpointDomainTests.DecimalNode>(node =>
                    node.HasNodeKey(row => row.Id));

                graph.Edges<GraphPrivateProofEndpointDomainTests.DecimalEdge>(edge =>
                    edge
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To)
                        .WhereSource(row => row.Id > 0)
                        .PrivateProofs(proof => proof
                            .Version()
                            .ToTable("DomainDecimalProofs")));
            });
        }
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Holds one arranged endpoint relation, its seeded rows and the native frame it reads through.</summary>
    private sealed record EndpointRelation(
        string Domain,
        NativeDatabase Database,
        NativeContext Context,
        GraphBinding Definition,
        GraphSourceDescriptor Owner,
        GraphPrivateProofSchema.Binding Binding,
        IProperty From,
        IProperty To,
        int FromCoordinate,
        int FromUse,
        int ToCoordinate,
        int ToUse,
        IProperty StoredFrom,
        IProperty StoredTo,
        Dictionary<IProperty, object?> ForwardValues,
        NativeParameterObservation OriginalTo,
        IDbContextTransaction Host,
        GraphExecutionScope Execution,
        MySqlGraphMutationBoundary Boundary,
        MySqlGraphMutationScope Frame,
        object First,
        object Second,
        object Narrowed
    );

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Holds what one native endpoint relation read observed.</summary>
    private sealed record ReverseRelationObservation(
        bool[] Matches,
        int Rows,
        object? InverseValue,
        int? InverseSize,
        int? InverseScale,
        NativeParameterObservation? InverseParameter,
        bool TrailingRow
    );
}
