namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(VolatileCases))]
    public async Task BasisQualifiesAsync_UnprovedVolatileNativeOutput_KeepsOneDirectReferenceOverMoreThanOneCopyBatch(
        string target,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureVolatileOutputModel,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        AddVolatileFixtureRows(host);
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = Scope(host, true);
        var nodes = scope.Nodes.Join(
            host
                .Set<NativeNode>()
                .AsNoTracking()
                .Where(row => row.GraphId == 7),
            node => node.Key,
            row => row.Id,
            (node, row) => node.Key);

        var query = shape switch
        {
            "projection" => nodes.Select(_ => EF.Functions.Random() > 0.5
                ? 1L
                : 0L),
            "private-projection" => scope.Nodes.Select(_ => EF.Functions.Random() > 0.5
                ? 1L
                : 0L),
            "filter" => nodes.Where(_ => EF.Functions.Random() >= 0),
            "order" => nodes.OrderBy(_ => EF.Functions.Random()),
            _ => scope.Nodes.Join(
                host
                    .Set<VolatileOutputHost>()
                    .AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (node, row) => node.Key),
        };

        // Act
        var qualified = await BasisQualifiesAsync(query, cancellationToken);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 145, true), cancellationToken);

        // Assert
        Assert.False(qualified);
        Assert.Equal(145L, page.TotalCount);
        Assert.Equal(145, page.Items.Count);

        if (shape is "projection" or "private-projection")
        {
            Assert.All(page.Items, value => Assert.InRange(value, 0L, 1L));
        }
        else
        {
            Assert.Equal(
                Enumerable
                    .Range(1, 145)
                    .Select(value => (long)value),
                page.Items.Order());
        }

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static void ConfigureVolatileOutputModel(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<VolatileOutputHost>()
            .ToTable("VolatileOutputHosts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<VolatileOutputHost>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<VolatileOutputHost>()
            .HasQueryFilter("OutputOnly", _ => EF.Functions.Random() >= 0);
    }

    private static void AddVolatileFixtureRows(
        NativeContext host
    )
    {
        host.Add(new NativeGraphInstance { Id = 7 });

        for (var index = 1; index <= 145; index++)
        {
            host.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = index,
                    Enabled = true,
                });

            host.Add(new VolatileOutputHost { Id = index });
        }
    }

    [Theory]
    [MemberData(nameof(GeneratedColumnCases))]
    public async Task BasisQualifiesAsync_ActualNativeGeneratedColumns_RequireMaterializedValuesForRepeatedHostCopy(
        string target,
        bool stored
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var isMariaDb = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target)
            .IsMariaDb;

        var expression = !stored && isMariaDb
            ? "FLOOR(RAND() * 1000000)"
            : "`Id` + 1";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model
                    .Entity<GeneratedOutputHost>()
                    .ToTable("GeneratedOutputHosts")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<GeneratedOutputHost>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model
                    .Entity<GeneratedOutputHost>()
                    .Property(row => row.Generated)
                    .HasComputedColumnSql(expression, stored);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        host.Add(new NativeGraphInstance { Id = 7 });

        for (var index = 1; index <= 145; index++)
        {
            host.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = index,
                    Enabled = true,
                });

            host.Add(new GeneratedOutputHost { Id = index });
        }

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = Scope(host, true)
            .Nodes
            .Join(
                host
                    .Set<GeneratedOutputHost>()
                    .AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (node, row) => row.Generated);

        // Act
        var qualified = await BasisQualifiesAsync(query, cancellationToken);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 145, true), cancellationToken);

        // Assert
        Assert.Equal(stored, qualified);
        Assert.Equal(145L, page.TotalCount);
        Assert.Equal(145, page.Items.Count);

        if (stored || !isMariaDb)
        {
            Assert.Equal(
                Enumerable
                    .Range(2, 145)
                    .Select(value => (long)value),
                page.Items);
        }
        else
        {
            Assert.All(page.Items, value => Assert.InRange(value, 0L, 999999L));
        }

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task BasisQualifiesAsync_OffPageNativeDecimalOutsideClrRange_IsNotBufferedByTheCandidate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model
                    .Entity<WideOutputHost>()
                    .ToTable("WideOutputHosts")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<WideOutputHost>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model
                    .Entity<WideOutputHost>()
                    .Property(row => row.Amount)
                    .HasColumnType("decimal(65,0)");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        host.Add(new NativeGraphInstance { Id = 7 });

        for (var index = 1; index <= 145; index++)
        {
            host.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = index,
                    Enabled = true,
                });

            host.Add(
                new WideOutputHost
                {
                    Id = index,
                    Amount = 1m,
                });
        }

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await host.Database.ExecuteSqlRawAsync(
            """
            UPDATE `WideOutputHosts` SET `Amount` =
            999999999999999999999999999999999999999999999999999999999999
            WHERE `Id` = 145
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = Scope(host, true)
            .Nodes
            .Join(
                host
                    .Set<WideOutputHost>()
                    .AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (node, row) => row.Amount);

        // Act
        var qualified = await BasisQualifiesAsync(query, cancellationToken);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        // Assert
        Assert.False(qualified);
        Assert.Equal(1m, Assert.Single(page.Items));
        Assert.Equal(145L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task BasisQualifiesAsync_NonInvolutiveHostConverter_UsesTheReferenceWithoutProviderReencoding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model
                    .Entity<NativeNode>()
                    .Property(row => row.Payload)
                    .HasConversion(
                        new ValueConverter<string?, string?>(
                            value => value == null
                                ? null
                                : value.ToLowerInvariant(),
                            value => value == null
                                ? null
                                : "[" + value + "]"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'Alpha ' WHERE `GraphId` = 7 AND `Id` = 1",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = Scope(host, true);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Payload,
                })
            .Where(row => row.Key == 1)
            .Select(row => row.Payload);

        // Act
        var qualified = await BasisQualifiesAsync(query, cancellationToken);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        // Assert
        Assert.False(qualified);
        Assert.Equal("[Alpha ]", Assert.Single(page.Items));
        Assert.Equal(1L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
