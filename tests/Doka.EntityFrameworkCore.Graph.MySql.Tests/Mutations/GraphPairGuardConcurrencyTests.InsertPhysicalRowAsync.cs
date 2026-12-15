namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task InsertPhysicalRowAsync_AnExistingZeroCompactParent_CannotBypassTheOrdinaryArcReferenceCheck(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false);
        var descriptor = operation.Binding.Descriptor;
        var nodeTable = descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactNode);
        var arcRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcTable = descriptor.Adjacency.Tables.Single(table => table.Role == arcRole);
        var zeroNode = await host
            .Set<Dictionary<string, object>>(nodeTable.EntityName)
            .AsNoTracking()
            .FirstAsync(row => EF.Property<ulong>(row, "Generation") == 1UL, cancellationToken);

        var candidate = await host
            .Set<Dictionary<string, object>>(arcTable.EntityName)
            .AsNoTracking()
            .SingleAsync(
                row => EF.Property<ulong>(row, "Generation") == 1UL && EF.Property<byte>(row, "Orientation") == 0,
                cancellationToken);

        var third = new Guid("33333333-3333-3333-3333-333333333333");
        const string thirdName = "zero-isolate";
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new GuardNode
            {
                Graph = 7,
                Tenant = 1,
                StorageId = third,
                Name = thirdName,
                Enabled = true,
            },
            cancellationToken);

        RetargetZeroNode(zeroNode, descriptor, third, thirdName);
        candidate["FromNode"] = 0UL;
        var expectedCheck = Assert.IsType<string>(
            PositiveReferenceCheck(host, arcTable.EntityName, "`FromNode` > 0")
                .Name);

        var mode = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var stringMapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        var changedMode = IncludeNoAutoValueOnZero(mode);

        Exception? failure = null;
        Exception? rejected = null;
        var zeroCount = -1L;
        var arcCount = -1L;

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, changedMode, false)],
                cancellationToken);

            // WHY: Explicit zero is legal native corruption under this owned test mode. Its
            // real scoped endpoint witness removes a missing-parent FK as an alternative oracle.
            await InsertPhysicalRowAsync(host, nodeTable, zeroNode, cancellationToken);
            zeroCount = await ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM {{
                    Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
                }} WHERE `Generation` = 1 AND `Node` = 0
                """,
                cancellationToken);

            // Act
            rejected = await Record.ExceptionAsync(() => InsertPhysicalRowAsync(
                host,
                arcTable,
                candidate,
                cancellationToken));

            arcCount = await CountRoleAsync(host, descriptor, arcRole, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.Equal(1L, zeroCount);
        var native = Assert.IsType<MySqlException>(rejected);
        Assert.Equal(
            MySqlTestSessionFacts.IsMariaDb(host)
                ? 4025
                : 3819,
            native.Number);

        Assert.Contains(expectedCheck, native.Message, StringComparison.Ordinal);
        Assert.Equal(4L, arcCount);
        Assert.Equal(mode, restored);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task InsertPhysicalRowAsync_AnExistingZeroOriginalParent_CannotBypassItsOrdinaryReferenceCheck(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false);
        var descriptor = operation.Binding.Descriptor;
        var adjacency = descriptor.Adjacency!;
        var map = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactOriginal);
        var role = named
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc;

        var consumer = adjacency.Tables.Single(table => table.Role == role);
        var zeroOriginal = await host
            .Set<Dictionary<string, object>>(map.EntityName)
            .AsNoTracking()
            .SingleAsync(row => EF.Property<ulong>(row, "Generation") == 1UL, cancellationToken);

        var root = host
            .Set<Dictionary<string, object>>(consumer.EntityName)
            .AsNoTracking()
            .Where(row => EF.Property<ulong>(row, "Generation") == 1UL);

        if (!named)
        {
            root = root.Where(row => EF.Property<byte>(row, "Orientation") == 0);
        }

        var candidate = await root.SingleAsync(cancellationToken);
        var physical = new Guid("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        const string logical = "zero-original";
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new GuardOriginalB
            {
                Graph = 7,
                Tenant = 1,
                StorageId = physical,
                Name = logical,
                From = FirstName,
                To = FirstName,
                FromStorageId = s_firstNode,
                ToStorageId = s_firstNode,
                Enabled = true,
            },
            cancellationToken);

        RetargetZeroOriginal(zeroOriginal, candidate, descriptor, physical, logical, named);

        var expectedCheck = Assert.IsType<string>(
            PositiveReferenceCheck(host, consumer.EntityName, "`Original` > 0")
                .Name);

        var mode = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var stringMapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        var changedMode = IncludeNoAutoValueOnZero(mode);

        Exception? failure = null;
        Exception? rejected = null;
        var zeroCount = -1L;

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, changedMode, false)],
                cancellationToken);

            await InsertPhysicalRowAsync(host, map, zeroOriginal, cancellationToken);
            zeroCount = await ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM {{
                    Table(host, descriptor, GraphAdjacencyTableRole.CompactOriginal)
                }} WHERE `Generation` = 1 AND `Original` = 0
                """,
                cancellationToken);

            // Act
            rejected = await Record.ExceptionAsync(() => InsertPhysicalRowAsync(
                host,
                consumer,
                candidate,
                cancellationToken));
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.Equal(1L, zeroCount);
        var native = Assert.IsType<MySqlException>(rejected);
        Assert.Equal(
            MySqlTestSessionFacts.IsMariaDb(host)
                ? 4025
                : 3819,
            native.Number);

        Assert.Contains(expectedCheck, native.Message, StringComparison.Ordinal);
        Assert.Equal(mode, restored);
    }

    private static void RetargetZeroNode(
        Dictionary<string, object> zeroNode,
        GraphModelDescriptor descriptor,
        Guid third,
        string thirdName
    )
    {
        var canonical = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
            .Key!;

        var namePart = canonical.Components.Single(component => component.Path[^1] is nameof(GuardNodeKey.Name));
        zeroNode["Node"] = 0UL;
        zeroNode["N" + namePart.Index.ToString(CultureInfo.InvariantCulture)] = thirdName;
        var witness =
            descriptor.Adjacency!.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node);

        for (var index = 0; index < witness.PrincipalTuple.Count; index++)
        {
            if (witness.PrincipalTuple[index].Name is nameof(GuardNode.StorageId))
            {
                zeroNode[witness.WitnessTuple[index].Name] = third;
            }
            else if (witness.PrincipalTuple[index].Name is nameof(GuardNode.Name))
            {
                zeroNode[witness.WitnessTuple[index].Name] = thirdName;
            }
        }
    }

    private static void RetargetZeroOriginal(
        Dictionary<string, object> zeroOriginal,
        Dictionary<string, object> candidate,
        GraphModelDescriptor descriptor,
        Guid physical,
        string logical,
        bool named
    )
    {
        var adjacency = descriptor.Adjacency!;
        var original = adjacency.Originals.Single(original => original.SourcePaths.Contains(
            descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(GuardOriginalB))
                .Path));

        zeroOriginal["Original"] = 0UL;

        for (var index = 0; index < original.ScopedPrincipalTuple.Count; index++)
        {
            if (original.ScopedPrincipalTuple[index].Name is nameof(GuardOriginalB.StorageId))
            {
                zeroOriginal[original.WitnessTuple[index].Name] = physical;
            }
            else if (original.ScopedPrincipalTuple[index].Name is nameof(GuardOriginalB.Name))
            {
                zeroOriginal[original.WitnessTuple[index].Name] = logical;
            }
        }

        candidate["Original"] = 0UL;

        if (named)
        {
            var key = descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                .Key!;

            var part = key.Components.Single(component => component.Path[^1] is nameof(GuardEdgeKey.Name));
            var name = "L" + part.Index.ToString(CultureInfo.InvariantCulture);
            zeroOriginal[name] = logical;
            candidate[name] = logical;
        }
        else
        {
            // WHY: The new self pair has a distinct simple primary address and real endpoint parents.
            // Its rejected insert cannot be explained by the existing nonself pair's unique constraint.
            candidate["FromNode"] = candidate["ToNode"];
        }
    }

    private static ICheckConstraint PositiveReferenceCheck(
        DbContext host,
        string entityName,
        string predicate
    ) => host
        .GetService<IDesignTimeModel>()
        .Model
        .FindEntityType(entityName)!
        .GetCheckConstraints()
        .Single(check => check.Sql.Contains(predicate, StringComparison.Ordinal));
}
