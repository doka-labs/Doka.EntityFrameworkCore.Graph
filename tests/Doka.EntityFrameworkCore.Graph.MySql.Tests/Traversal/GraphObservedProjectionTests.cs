namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Compares observed-carrier operands with actual ordinary EF scalar and navigation queries.</summary>
public sealed class GraphObservedProjectionTests
{
    private static readonly long[] s_expectedLong301L302L = [301L, 302L];
    private static readonly long[] s_expectedLong0L0L0L = [0L, 0L, 0L];
    private static readonly long[] s_expectedLong11L11L12L = [11L, 11L, 12L];
    private static readonly long[] s_expectedLong1011L = [1011L];
    private readonly GraphDatabaseFixture _fixture;

    public GraphObservedProjectionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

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

    /// <summary>Preserves complete FK tuples and distinct endpoint occurrences using real native collation.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToArrayAsync_MappedEndpointOperands_EqualOrdinaryNavigationScalars(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var source = definition.Sources.Single(value => value.Metadata.ClrType == typeof(Relationship));
        var from = GraphWorksetDescriptor.ObservedLayout(definition, source, source.SourceKey!);
        var to = GraphWorksetDescriptor.ObservedLayout(definition, source, source.TargetKey!);
        var edge = Expression.Parameter(typeof(Relationship), "edge");
        var constructor = typeof(EndpointRead).GetConstructor(
                [typeof(long), typeof(long), typeof(long), typeof(string), typeof(string)])
            ?? throw new InvalidOperationException("The fixture scalar constructor is unavailable.");

        var body = Expression.New(
            constructor,
            Expression.Property(edge, nameof(Relationship.Id)),
            EndpointScalar(from, nameof(Principal.Code)),
            EndpointScalar(to, nameof(Principal.Code)),
            EndpointScalar(from, nameof(PrincipalBase.Tag)),
            EndpointScalar(to, nameof(PrincipalBase.Tag)));

        var query = MySqlGraphSourceQuery.Select<EndpointRead>(
            context
                .Set<Relationship>()
                .OrderBy(value => value.Id),
            Expression.Lambda(body, edge));

        using var observation = database.Probe.Observe();

        // Act
        var expected = await context
            .Set<Relationship>()
            .OrderBy(value => value.Id)
            .Select(value => new EndpointRead(
                value.Id,
                value.From.Code,
                value.To.Code,
                value.From.Tag,
                value.To.Tag))
            .ToArrayAsync(cancellationToken);

        var actual = await query.ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedLong301L302L, expected.Select(value => value.Id));
        Assert.Equal(12L, expected[1].From);
        Assert.Equal(expected, actual);
        Assert.NotSame(from.Endpoint, to.Endpoint);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);

        Expression EndpointScalar(
            GraphObservedRelationLayout layout,
            string name
        )
        {
            var root = CarrierRoot(context, layout);
            var original = Expression.Parameter(layout.Source.Metadata.ClrType, "originalPrincipal");
            var carrier = Expression.Parameter(root.ElementType, "observedPrincipal");
            var predicate = GraphRelationalEndpointMembership.Match(layout.Endpoint, layout.Source, edge, original);
            root = MySqlGraphSourceQuery.Where(
                root,
                Expression.Lambda(
                    MySqlGraphSourceQuery.RemapObserved(layout, original, carrier, predicate),
                    carrier));

            var property = layout.Source.Metadata.FindProperty(name)
                ?? throw new InvalidOperationException("The actual principal scalar is unavailable.");

            var scalar = MySqlGraphSourceQuery.RemapObserved(
                layout,
                original,
                carrier,
                GraphRelationalProjection.Property(original, property));

            return MySqlGraphSourceQuery.First(root, Expression.Lambda(scalar, carrier));
        }
    }

    /// <summary>Keeps literal families and native canonical counts for distinct row occurrences.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToArrayAsync_MappedCanonicalIdentity_RetainsLiteralsAndSameTypeOccurrences(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var layout = Layout(definition, typeof(Relationship));
        var alias = Layout(definition, typeof(AliasRelationship));
        var root = MySqlGraphSourceQuery.Ordered(
            CarrierRoot(context, layout),
            layout
                .PrimaryKey
                .Select(index => layout.Fields[index].Carrier)
                .ToArray());

        var original = Expression.Parameter(typeof(Principal), "sameName");
        var other = Expression.Parameter(typeof(Principal), "sameName");
        var row = Expression.Parameter(root.ElementType, "left");
        var right = Expression.Parameter(root.ElementType, "right");
        var predicate = GraphRelationalCanonicalIdentity.Equal(
            layout.Source.Key!,
            original,
            layout.Source.Key!,
            other);

        predicate = MySqlGraphSourceQuery.RemapObserved(layout, original, row, predicate);
        predicate = MySqlGraphSourceQuery.RemapObserved(layout, other, right, predicate);
        var matches = MySqlGraphSourceQuery.Where(root, Expression.Lambda(predicate, right));
        var count = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.LongCount),
            [root.ElementType],
            matches.Expression);

        var reflected = typeof(Principal).GetProperty(nameof(PrincipalBase.StorageId))
            ?? throw new InvalidOperationException("The inherited fixture member is unavailable.");

        var declared = layout.Source.Metadata.FindProperty(nameof(PrincipalBase.StorageId))
                ?.PropertyInfo
            ?? throw new InvalidOperationException("The actual mapped fixture member is unavailable.");

        // WHY: The source expression reflects through the derived type, while EF owns the base declaration.
        Assert.Equal(typeof(Principal), reflected.ReflectedType);
        Assert.Equal(typeof(PrincipalBase), declared.ReflectedType);
        Assert.Equal(declared.DeclaringType, reflected.DeclaringType);
        Assert.False(declared.Equals(reflected));
        Assert.True(declared.HasSameMetadataDefinitionAs(reflected));
        var storage = MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            row,
            Expression.Property(original, nameof(PrincipalBase.StorageId)));

        var constructor = typeof(ClaimCount).GetConstructor([typeof(long), typeof(long)])
            ?? throw new InvalidOperationException("The fixture count constructor is unavailable.");

        var query = MySqlGraphSourceQuery.Select<ClaimCount>(
            root,
            Expression.Lambda(Expression.New(constructor, storage, count), row));

        var literalMatches = CrossFamilyCount(context, layout, alias);

        // Act
        var expected = await context
            .Set<Principal>()
            .Where(value => value.GraphId == 7)
            .OrderBy(value => value.StorageId)
            .Select(value => new ClaimCount(
                value.StorageId,

                // WHY: The EF expression is fully materialized by the awaited ToArrayAsync before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                context
                    .Set<Principal>()
                    .LongCount(candidate => candidate.GraphId == 7
                        && candidate.Code == value.Code
                        && candidate.Tag == value.Tag)))
            .ToArrayAsync(cancellationToken);

        var actual = await query.ToArrayAsync(cancellationToken);
        var differentFamily = await literalMatches.ToArrayAsync(cancellationToken);
        var nativeScalarMatches = await context
            .Set<Principal>()
            .LongCountAsync(
                value =>
                    context
                        .Set<AliasPrincipal>()
                        .Any(candidate => value.Code == candidate.DecodedCode
                            && value.Tag == candidate.Tag),
                cancellationToken);

        // Assert
        Assert.Equal(new[] { new ClaimCount(101, 2), new ClaimCount(102, 2), new ClaimCount(103, 1) }, expected);
        Assert.Equal(expected, actual);
        Assert.Equal(2L, nativeScalarMatches);
        Assert.Equal(s_expectedLong0L0L0L, differentFamily);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves distinct model converters on a shared physical column.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ToArrayAsync_SharedColumnScalars_KeepDistinctConvertersAndNullableInheritedFields(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var layout = Layout(definition, typeof(Relationship));
        var alias = Layout(definition, typeof(AliasRelationship));
        var first = Scalar(context, layout, nameof(Principal.Code));
        var second = Scalar(context, alias, nameof(AliasPrincipal.DecodedCode));
        var mapped = layout.Fields.Single(field => field.Origin.Name == nameof(Principal.Code));

        // Act
        var expected = await context
            .Set<Principal>()
            .OrderBy(value => value.StorageId)
            .Select(value => value.Code)
            .ToArrayAsync(cancellationToken);

        var expectedAlias = await context
            .Set<AliasPrincipal>()
            .Select(value => value.DecodedCode)
            .ToArrayAsync(cancellationToken);

        var actual = await first.ToArrayAsync(cancellationToken);
        var actualAlias = await second.ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(typeof(long?), mapped.Carrier.ClrType);
        Assert.Equal(
            typeof(PrincipalBase),
            layout.Source.Metadata.FindPrimaryKey()!.Properties[0].DeclaringType.ClrType);

        Assert.Equal(s_expectedLong11L11L12L, expected);
        Assert.Equal(s_expectedLong1011L, expectedAlias);
        Assert.Equal(expected, actual);
        Assert.Equal(expectedAlias, actualAlias);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects an unconsumed entity or foreign source without substituting a same-name variable.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task RemapObserved_OperandBinding_RejectsForeignSourcesMissingFieldsAndBareEntityUses(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var layout = Layout(definition, typeof(Relationship));
        var original = Expression.Parameter(typeof(Principal), "original");
        var foreign = Expression.Parameter(typeof(AliasPrincipal), "original");
        var carrier = Expression.Parameter(layout.Fields[0].Carrier.DeclaringType.ClrType, "carrier");

        // Act
        var wrongSource = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            foreign,
            carrier,
            Expression.Property(foreign, nameof(AliasPrincipal.DecodedCode))));

        var missingField = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            Expression.Property(original, nameof(PrincipalBase.Visible))));

        var bareEntity = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            Expression.Convert(original, typeof(object))));

        var aliasProperty = Expression.Property(
            Expression.Convert(original, typeof(IStorageAlias)),
            nameof(IStorageAlias.StorageId));

        var otherDeclaration = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            aliasProperty));

        var foreignField = Expression.Field(
            Expression.Convert(
                Expression.Convert(original, typeof(object)),
                typeof(ForeignStorage)),
            nameof(ForeignStorage.StorageId));

        var otherMemberKind = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            foreignField));

        // Assert
        Assert.IsType<GraphQueryException>(wrongSource);
        Assert.IsType<GraphQueryException>(missingField);
        Assert.IsType<GraphQueryException>(bareEntity);
        Assert.IsType<GraphQueryException>(otherDeclaration);
        Assert.IsType<GraphQueryException>(otherMemberKind);
        Assert.Equal(0, database.Probe.OpenReaders);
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
        var body = MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            Expression.Property(original, name));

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
            Expression.Lambda(
                MySqlGraphSourceQuery.Any(
                    ordinary,
                    Expression.Lambda(same, principal)),
                carrier));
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

    /// <summary>Provides inherited principal coordinates and genuine Host visibility.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class PrincipalBase : INativeHostEntity, IStorageAlias
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the alternate native FK value.</summary>
        public string Alternate { get; set; } = string.Empty;

        /// <summary>Gets or sets inherited canonical text.</summary>
        public string Tag { get; set; } = string.Empty;

        /// <summary>Gets or sets actual ordinary Host visibility.</summary>
        public bool Visible { get; set; }

        /// <inheritdoc />
        long IStorageAlias.StorageId => -7;
    }

    /// <summary>Declares a same-name member which is not the mapped property definition.</summary>
    public interface IStorageAlias
    {
        /// <summary>Gets a distinct unmapped view of a row.</summary>
        long StorageId { get; }
    }

    /// <summary>Supplies an unrelated same-name field without granting a source-entity cast.</summary>
    public sealed class ForeignStorage
    {
        /// <summary>Retains the unrelated field value.</summary>
        internal long StorageId = -7;
    }

    /// <summary>Uses a nonnullable model value in a physically nullable inherited table.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Principal : PrincipalBase
    {
        /// <summary>Gets or sets the original canonical code.</summary>
        public long Code { get; set; }
    }

    /// <summary>Reads the same physical column through a different actual mapped converter.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasPrincipal : PrincipalBase
    {
        /// <summary>Gets or sets the independently converted Host version.</summary>
        public long DecodedCode { get; set; }

        /// <summary>Gets or sets the compatible canonical coordinate independently of the Host version codec.</summary>
        public long CanonicalCode { get; set; }
    }

    /// <summary>Declares two independent navigation occurrences of the same actual principal source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Relationship : INativeHostEntity
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets source alternate identity.</summary>
        public string FromAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets target alternate identity.</summary>
        public string ToAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets the source principal.</summary>
        public Principal From { get; set; } = null!;

        /// <summary>Gets or sets the target principal.</summary>
        public Principal To { get; set; } = null!;
    }

    /// <summary>Declares a different source layout for the sibling's shared physical code.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasRelationship : INativeHostEntity
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets source alternate identity.</summary>
        public string FromAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets target alternate identity.</summary>
        public string ToAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets the source principal.</summary>
        public AliasPrincipal From { get; set; } = null!;

        /// <summary>Gets or sets the target principal.</summary>
        public AliasPrincipal To { get; set; } = null!;
    }
}
