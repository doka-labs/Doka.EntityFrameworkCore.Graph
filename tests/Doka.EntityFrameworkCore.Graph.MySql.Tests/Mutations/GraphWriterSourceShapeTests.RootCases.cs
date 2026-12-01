namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    /// <summary>Gets typed/named or base/derived roots as distinct native cases.</summary>
    public static TheoryData<string, bool> RootCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets both known non-TPH public-API restrictions.</summary>
    public static TheoryData<string, string> NonTphCases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, "TPT");
                cases.Add(target.Alias, "TPC");
            }

            return cases;
        }
    }

    /// <summary>Separates admitted and rejected split/owned dependency changes.</summary>
    public static TheoryData<string, bool, bool> DependencyCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Gets physical/view controls under default and disabled derived merging.</summary>
    public static TheoryData<string, string, bool> ViewCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var algorithm in new[] { "Physical", "MERGE", "TEMPTABLE", "UNDEFINED" })
                {
                    cases.Add(target.Alias, algorithm, false);
                    cases.Add(target.Alias, algorithm, true);
                }
            }

            return cases;
        }
    }

    private static IQueryable<WriterReadRow> CurrentPrincipal(
        WriterReadBasisContext context,
        bool named,
        long graph,
        Guid id
    ) => named
        ? WriterReadBasisFixture.ProjectNodes(
            WriterReadBasisFixture
                .CurrentNamedRoot(
                    context,
                    graph,
                    id,
                    WriterReadLock.Share)
                .Where(row => row.Enabled))
        : WriterReadBasisFixture.ProjectNodes(
            WriterReadBasisFixture
                .CurrentRoot(
                    context,
                    graph,
                    id,
                    WriterReadLock.Share)
                .Where(row => row.Enabled));

    private static IQueryable<WriterReadRow> OrdinaryPrincipal(
        WriterReadBasisContext context,
        bool named,
        long graph,
        Guid id
    ) => named
        ? WriterReadBasisFixture.ProjectNodes(
            context
                .NamedNodes()
                .AsNoTracking()
                .IgnoreAutoIncludes()
                .Where(row => row.GraphId == graph && row.PublicId == id && row.Enabled))
        : WriterReadBasisFixture.ProjectNodes(
            WriterReadBasisFixture
                .OrdinaryRoot(context, graph, id)
                .Where(row => row.Enabled));

    private static IQueryable<ShapeRead> ConvertedRoot(
        ShapeContext context,
        long tenant,
        long graph
    ) => Locked(
            context.Set<ConvertedNode>(),
            context,
            context.Model.FindEntityType(typeof(ConvertedNode))!,
            graph,
            s_primaryId,
            tenant)
        .Where(row => row.Enabled)
        .Select(row => new ShapeRead(row.StorageId, row.GraphId, row.PublicId, row.Enabled, row.Version, row.Payload));

    private static IQueryable<ShapeRead> TphRoot(
        ShapeContext context,
        bool derived,
        Guid id
    )
    {
        var root = derived
            ? Locked(context.Set<MemberNode>(), context, context.Model.FindEntityType(typeof(MemberNode))!, 7, id)
            : Locked(
                    context.Set<HierarchyNode>(),
                    context,
                    context.Model.FindEntityType(typeof(HierarchyNode))!,
                    7,
                    id)
                .OfType<MemberNode>();

        return root
            .Where(row => row.Enabled)
            .Select(row => new ShapeRead(
                row.StorageId,
                row.GraphId,
                row.PublicId,
                row.Enabled,
                row.Version,
                row.MemberNote));
    }

    private static IQueryable<ShapeRead> SharedProjection(
        IQueryable<SharedOwner> root
    ) => root.Select(row => new ShapeRead(
        row.StorageId,
        row.GraphId,
        row.PublicId,
        row.Detail.Enabled,
        row.Detail.Version,
        row.Detail.Payload));

    private static IQueryable<ShapeRead> ViewProjection(
        IQueryable<ViewRow> root
    ) => root.Select(row => new ShapeRead(
        row.StorageId,
        row.GraphId,
        row.PublicId,
        row.Enabled,
        row.Version,
        row.Payload));

    private static IQueryable<TEntity> Locked<TEntity>(
        DbSet<TEntity> set,
        DbContext context,
        IEntityType entity,
        long graph,
        Guid id,
        long? tenant = null
    )
        where TEntity : class
    {
        var sql = LockingSourceSql(context, entity, tenant.HasValue);
        using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        List<object> parameters =
        [
            entity.FindProperty("GraphId")!
                .GetRelationalTypeMapping()
                .CreateParameter(command, "graph", graph, false),
            entity.FindProperty("PublicId")!
                .GetRelationalTypeMapping()
                .CreateParameter(command, "node", id, false),
        ];

        if (tenant is { } scopeTenant)
        {
            parameters.Add(
                entity.FindProperty("TenantId")!
                    .GetRelationalTypeMapping()
                    .CreateParameter(command, "tenant", scopeTenant, false));
        }

        return set

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .FromSqlRaw(sql, parameters.ToArray())
            .AsNoTracking()
            .IgnoreAutoIncludes();
    }

    /// <summary>Builds complete locking SQL from quoted mapped identifiers and scope shape only.</summary>
    /// <remarks>Graph, node and tenant values enter only the separate mapped DbParameters.</remarks>
    private static string LockingSourceSql(
        DbContext context,
        IEntityType entity,
        bool includeTenant
    )
    {
        var store = Store(entity);
        var helper = context.GetService<ISqlGenerationHelper>();
        var root = entity.GetRootType();
        var columns = new[] { root }
            .Concat(root.GetDerivedTypes())
            .SelectMany(type => type.GetDeclaredProperties())
            .Select(property => property.GetColumnName(store))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Select(name => $$"""n.{{helper.DelimitIdentifier(name)}}""");

        var sql = $$"""
            SELECT {{string.Join(", ", columns)}}
            FROM {{helper.DelimitIdentifier(store.Name, store.Schema)}} AS n
            WHERE n.{{helper.DelimitIdentifier(entity.FindProperty("GraphId")!.GetColumnName(store)!)}} = @graph
            AND n.{{helper.DelimitIdentifier(entity.FindProperty("PublicId")!.GetColumnName(store)!)}} = @node
            """;

        if (includeTenant)
        {
            sql += $$"""
                 AND n.{{helper.DelimitIdentifier(entity.FindProperty("TenantId")!.GetColumnName(store)!)}} =
                @tenant
                """;
        }

        return $$"""{{sql}} LOCK IN SHARE MODE""";
    }

    private static StoreObjectIdentifier Store(
        IEntityType entity
    ) => entity.GetViewName() is { } view
        ? StoreObjectIdentifier.View(view, entity.GetViewSchema())
        : StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());

    private static ShapeContext CreateShape(
        WriterReadBasisFixture fixture,
        ShapeProfile profile
    )
    {
        var options = new DbContextOptionsBuilder<ShapeContext>();
        fixture.Database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(ServiceDescriptor.Singleton<IModelCacheKeyFactory, ShapeModelCacheKeyFactory>()));

        return new ShapeContext(options.Options, profile);
    }
}
