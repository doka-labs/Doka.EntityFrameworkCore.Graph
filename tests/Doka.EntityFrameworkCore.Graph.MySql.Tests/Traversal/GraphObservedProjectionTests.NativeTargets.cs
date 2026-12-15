namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphObservedProjectionTests
{
    /// <summary>Uses every selected native server without manufacturing an observed-relation capability.</summary>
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

    private static GraphObservedRelationLayout Layout(
        GraphModelDescriptor definition,
        Type dependent
    )
    {
        var source = definition.Sources.Single(value => value.Metadata.ClrType == dependent);

        return GraphWorksetDescriptor.ObservedLayout(definition, source, source.SourceKey!);
    }

    private static IQueryable<long> Scalar(
        DbContext context,
        GraphObservedRelationLayout layout,
        string name
    )
    {
        var query = CarrierRoot(context, layout);
        var original = Expression.Parameter(layout.Source.Metadata.ClrType, "modelScalar");
        var carrier = Expression.Parameter(query.ElementType, "carrierScalar");
        var body = MySqlGraphSourceQuery.RemapObserved(layout, original, carrier, Expression.Property(original, name));

        var storage = layout.Fields.Single(field => field.Origin.Name == nameof(PrincipalBase.StorageId))
            .Carrier;

        query = MySqlGraphSourceQuery.Ordered(query, [storage]);

        return MySqlGraphSourceQuery.Select<long>(query, Expression.Lambda(body, carrier));
    }

    private static IQueryable<long> CrossFamilyCount(
        DbContext context,
        GraphObservedRelationLayout first,
        GraphObservedRelationLayout second
    )
    {
        var root = CarrierRoot(context, first);
        var aliases = CarrierRoot(context, second);
        var original = Expression.Parameter(first.Source.Metadata.ClrType, "principal");
        var other = Expression.Parameter(second.Source.Metadata.ClrType, "principal");
        var row = Expression.Parameter(root.ElementType, "principal");
        var alias = Expression.Parameter(aliases.ElementType, "principal");
        var predicate = GraphRelationalCanonicalIdentity.Equal(first.Source.Key!, original, second.Source.Key!, other);
        predicate = MySqlGraphSourceQuery.RemapObserved(first, original, row, predicate);
        predicate = MySqlGraphSourceQuery.RemapObserved(second, other, alias, predicate);
        var matched = MySqlGraphSourceQuery.Where(aliases, Expression.Lambda(predicate, alias));
        var count = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.LongCount),
            [aliases.ElementType],
            matched.Expression);

        return MySqlGraphSourceQuery.Select<long>(root, Expression.Lambda(count, row));
    }

    private static IQueryable CarrierRoot(
        DbContext context,
        GraphObservedRelationLayout layout
    )
    {
        // WHY: This fixture tests pure EF operand composition. It creates no published relation,
        // proof permission or lifetime capability; real producer admission is tested separately.
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = StoreObjectIdentifier.Create(layout.Source.Metadata, StoreObjectType.Table)
            ?? throw new InvalidOperationException("The fixture principal table is unavailable.");

        var columns = layout.Fields.Select(field => $$"""
            p.{{
                helper.DelimitIdentifier(field.Origin.GetColumnName(table)!)
            }} AS {{helper.DelimitIdentifier(field.Carrier.Name)}}
            """);

        var sql = $$"""
            SELECT CAST(0 AS SIGNED) AS `Sequence`, {{string.Join(", ", columns)}}
            FROM {{helper.DelimitIdentifier(table.Name, table.Schema)}} AS p
            """;

        var query = MySqlGraphSourceQuery.SqlRoot(
            context,
            (IEntityType)layout.Fields[0].Carrier.DeclaringType,
            MySqlGraphSourceQuery.SqlRootLiteral(sql),
            []);

        var original = Expression.Parameter(layout.Source.Metadata.ClrType, "physicalOriginal");
        var principal = Expression.Parameter(layout.Source.Metadata.ClrType, "physicalPrincipal");
        var carrier = Expression.Parameter(query.ElementType, "physicalCarrier");
        var ordinary = MySqlGraphSourceQuery.ScopeOnly(
            MySqlGraphSourceQuery.Root(context, layout.Source.Metadata),
            layout.Source,
            GraphInstanceKey.Of(7L));

        var same = MySqlGraphPhysicalIdentity.Same(layout.Source, original, layout.Source, principal);
        same = MySqlGraphSourceQuery.RemapObserved(layout, original, carrier, same);

        return MySqlGraphSourceQuery.Where(
            query,
            Expression.Lambda(MySqlGraphSourceQuery.Any(ordinary, Expression.Lambda(same, principal)), carrier));
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `ObservedGraphs` (`Id`) VALUES (7)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `ObservedPrincipals` (`StorageId`,`GraphId`,`Alternate`,`Tag`,`Visible`,
                `RowKind`,`Code`,`CanonicalCode`)
                VALUES (101,7,'from','cafe',1,'A',11,NULL),(102,7,'to','CAFE',1,'A',11,NULL), (103,7,
                'graph-hidden','x',1,'A',12,NULL),(104,7,'host-hidden','x',0,'A',13,NULL), (105,7,'base',
                'x',1,'BASE',NULL,NULL),(201,7,'alias','cafe',1,'B',11,11)
                """,
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `ObservedRelationships` (`Id`,`GraphId`,`FromAlternate`,`ToAlternate`)
                VALUES (301,7,'FROM','to'),(302,7,'graph-hidden','from')
                """,
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `ObservedAliasRelationships` (`Id`,`GraphId`,`FromAlternate`,`ToAlternate`)
                VALUES (401,7,'alias','alias')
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

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<Instance>()
            .ToTable("ObservedGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        model
            .Entity<Instance>()
            .Property(value => value.Id)
            .ValueGeneratedNever();

        ConfigurePrincipals(model);
        ConfigureRelationships(model);
        ConfigureAliasRelationships(model);
        ConfigureGraph(model);
    }

    private static void ConfigurePrincipals(
        ModelBuilder model
    )
    {
        var principal = model.Entity<PrincipalBase>();
        principal
            .ToTable("ObservedPrincipals")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.StorageId);

        principal
            .Property(value => value.StorageId)
            .ValueGeneratedNever();

        principal
            .Property(value => value.Alternate)
            .HasMaxLength(32);

        principal
            .Property(value => value.Tag)
            .HasMaxLength(32);

        principal.HasAlternateKey(value => new
        {
            value.GraphId,
            value.Alternate,
        });

        principal.HasQueryFilter(value => value.Visible);
        principal
            .HasDiscriminator<string>("RowKind")
            .HasValue<PrincipalBase>("BASE")
            .HasValue<Principal>("A")
            .HasValue<AliasPrincipal>("B");

        model
            .Entity<Principal>()
            .Property(value => value.Code)
            .HasColumnName("Code");

        model
            .Entity<AliasPrincipal>()
            .Property(value => value.DecodedCode)
            .HasColumnName("Code")
            .HasConversion(new ValueConverter<long, long>(value => value - 1000L, value => value + 1000L));
    }

    private static void ConfigureRelationships(
        ModelBuilder model
    )
    {
        var edge = model.Entity<Relationship>();
        edge
            .ToTable("ObservedRelationships")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        edge
            .Property(value => value.Id)
            .ValueGeneratedNever();

        edge
            .Property(value => value.FromAlternate)
            .HasMaxLength(32);

        edge
            .Property(value => value.ToAlternate)
            .HasMaxLength(32);

        edge
            .HasOne(value => value.From)
            .WithMany()
            .HasForeignKey(value => new
            {
                value.GraphId,
                value.FromAlternate,
            })
            .HasPrincipalKey(value => new
            {
                value.GraphId,
                value.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);

        edge
            .HasOne(value => value.To)
            .WithMany()
            .HasForeignKey(value => new
            {
                value.GraphId,
                value.ToAlternate,
            })
            .HasPrincipalKey(value => new
            {
                value.GraphId,
                value.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureAliasRelationships(
        ModelBuilder model
    )
    {
        var alias = model.Entity<AliasRelationship>();
        alias
            .ToTable("ObservedAliasRelationships")
            .UseStorageEngine("InnoDB")
            .HasKey(value => value.Id);

        alias
            .Property(value => value.Id)
            .ValueGeneratedNever();

        alias
            .Property(value => value.FromAlternate)
            .HasMaxLength(32);

        alias
            .Property(value => value.ToAlternate)
            .HasMaxLength(32);

        alias
            .HasOne(value => value.From)
            .WithMany()
            .HasForeignKey(value => new
            {
                value.GraphId,
                value.FromAlternate,
            })
            .HasPrincipalKey(value => new
            {
                value.GraphId,
                value.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);

        alias
            .HasOne(value => value.To)
            .WithMany()
            .HasForeignKey(value => new
            {
                value.GraphId,
                value.ToAlternate,
            })
            .HasPrincipalKey(value => new
            {
                value.GraphId,
                value.Alternate,
            })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureGraph(
        ModelBuilder model
    )
    {
        var key = GraphKey.Components(
            (CanonicalKey value) => new CanonicalKey(value.Family, value.Id, value.Tag),
            value => new CanonicalKey(value.Family, value.Id, value.Tag));

        model.HasGraph<ObservedGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Instance>(source => source.HasGraphKey(value => value.Id));
            graph.HostNodes<Principal>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(key, value => new CanonicalKey(1, value.Code, value.Tag))
                .WhereSource(value => value.Code != 12));

            graph.HostNodes<AliasPrincipal>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(key, value => new CanonicalKey(2, value.CanonicalCode, value.Tag))
                .HasVersion(value => value.DecodedCode));

            graph.Edges<Relationship>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            graph.Edges<AliasRelationship>(source => source
                .HasGraphKey(value => value.GraphId)
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));
        });
    }

    /// <summary>Separates virtual family, inherited text and derived numeric canonical coordinates.</summary>
    public readonly record struct CanonicalKey(
        byte Family,
        long Id,
        string Tag
    );

    /// <summary>Retains independently selected scalar endpoint observations.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public readonly record struct EndpointRead(
        long Id,
        long From,
        long To,
        string FromTag,
        string ToTag
    );

    /// <summary>Retains an original physical row and its native canonical alias count.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public readonly record struct ClaimCount(
        long Storage,
        long Claims
    );

    /// <summary>Configures the pure mapper without any private-proof feature.</summary>
    public sealed class ObservedGraph : GraphAccess<long, CanonicalKey>;

    /// <summary>Supplies the actual graph domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets the domain.</summary>
        public long Id { get; set; }
    }
}
