namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    public static IEnumerable<object[]> VolatileCases()
    {
        foreach (var target in MariaDbTarget.Selected())
        {
            foreach (var shape in new[]
                {
                    "projection",
                    "private-projection",
                    "filter",
                    "order",
                    "Host-filter",
                })
            {
                yield return [target.Alias, shape];
            }
        }
    }

    [Theory]
    [MemberData(nameof(VolatileCases))]
    public async Task UnprovedVolatileNativeOutputKeepsOneDirectReferenceOverMoreThanOneCopyBatch(
        string target,
        string shape
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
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
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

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

            host.Add(new VolatileOutputHost { Id = index });
        }

        await host.SaveChangesAsync(token);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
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
        var qualified = await BasisQualifiesAsync(query, token);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 145, true), token);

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

    public static IEnumerable<object[]> GeneratedColumnCases()
    {
        foreach (var target in MariaDbTarget.Selected())
        {
            yield return [target.Alias, false];
            yield return [target.Alias, true];
        }
    }

    [Theory]
    [MemberData(nameof(GeneratedColumnCases))]
    public async Task ActualNativeGeneratedColumnsRequireMaterializedValuesForRepeatedHostCopy(
        string target,
        bool stored
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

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

        await host.SaveChangesAsync(token);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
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
        var qualified = await BasisQualifiesAsync(query, token);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 145, true), token);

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
    public async Task OffPageNativeDecimalOutsideCLRRangeIsNotBufferedByTheCandidate(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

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

        await host.SaveChangesAsync(token);
        host.ChangeTracker.Clear();
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `WideOutputHosts` SET `Amount` = "
            + "999999999999999999999999999999999999999999999999999999999999 WHERE `Id` = 145",
            token);

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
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
        var qualified = await BasisQualifiesAsync(query, token);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), token);

        // Assert
        Assert.False(qualified);
        Assert.Equal(1m, Assert.Single(page.Items));
        Assert.Equal(145L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task NullableRawNativeOrderIndexPreservesReferencePagesAndBothSeekDirections(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var direct = Scope(host, false)
            .Nodes
            .OrderBy(node => node.Key == 2
                ? (long?)null
                : node.Key)
            .Select(node => node.Key);

        var indexed = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms =
                        new GraphAlgorithmOptions { ResultBasisStrategy = GraphResultBasisStrategy.SharedIndexed },
                })
            .Nodes
            .OrderBy(node => node.Key == 2
                ? (long?)null
                : node.Key)
            .Select(node => node.Key);

        // Act
        var hasIndex = await BasisHasIndexAsync(indexed, token);
        var expected = await direct.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), token);
        var first = await indexed.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), token);
        var next = await indexed.ToPageAsync(
            new GraphPageRequest.Seek(
                first.After,
                SeekDirection.Forward,
                2,
                true),
            token);

        var previous = await indexed.ToPageAsync(
            new GraphPageRequest.Seek(
                next.Before,
                SeekDirection.Backward,
                2),
            token);

        var directNext = await direct.ToPageAsync(
            new GraphPageRequest.Seek(
                first.After,
                SeekDirection.Forward,
                2,
                true),
            token);

        // Assert
        Assert.True(hasIndex);
        Assert.Equal(new long[] { 2, 1 }, first.Items);
        Assert.Equal(expected.Items, first.Items);
        Assert.Equal(expected.After!.Export(), first.After!.Export());
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(directNext.Items, next.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(6L, first.TotalCount);
        Assert.Equal(6L, next.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private async Task<bool> BasisHasIndexAsync<T>(
        GraphQuery<T> query,
        CancellationToken token
    )
    {
        await using var read = new GraphQueryReadContext(query.Plan.Options, token, SetQueryOperation.Page);
        var relation = await query.OpenAsync(read, token);
        var basis = await GraphQueryPageBasis<T>.TryOpenAsync(relation, read, token);

        if (basis?.HasOrderIndex is not true)
        {
            await using var command = GraphSetCandidateComparisonTests.CreateBasisCommand(
                relation,
                read,
                out var layout);

            var original = command.CommandText;
            command.CommandText = "SELECT diagnostic.* FROM (\n" + original + "\n) AS diagnostic WHERE 1 = 0";
            await using var reader = await command.ExecuteReaderAsync(token);
            var schema = reader.GetColumnSchema();
            var fields = GraphResultBasisOrderIndex.Qualify(
                layout,
                relation.RawOrder,
                schema,
                read.PageBasisPlatform!.CanIndex,
                ordinal => "p" + ordinal);

            _output.WriteLine(
                "NULLABLE_BASIS_INDEX_DIAGNOSTIC "
                + JsonSerializer.Serialize(
                    new
                    {
                        BasisExists = basis is not null,
                        layout.TotalNativeProjection,
                        layout.StableNativeValues,
                        layout.RepeatableNativeEvaluation,
                        IndexFields = fields,
                        Sql = original,
                        Shape = GraphResultBasisQualification.Inspect(layout, relation.RawOrder, false, true),
                        Orders = relation.RawOrder.Select((term, index) => new
                        {
                            ModelType = term.Key.ReturnType.FullName,
                            MappingType = layout.Mappings[layout.Ordinals[index + 1]].ClrType.FullName,
                            layout.Mappings[layout.Ordinals[index + 1]].StoreType,
                            NativeType = schema[layout.Ordinals[index + 1]].DataType?.FullName,
                            NativeName = schema[layout.Ordinals[index + 1]].DataTypeName,
                            Converter = term.PositionConverter?.GetType()
                                .FullName,
                        }),
                    }));
        }

        return basis?.HasOrderIndex ?? false;
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task NonInvolutiveHostConverterUsesTheReferenceWithoutProviderReencoding(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'Alpha ' WHERE `GraphId` = 7 AND `Id` = 1",
            token);

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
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
        var qualified = await BasisQualifiesAsync(query, token);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), token);

        // Assert
        Assert.False(qualified);
        Assert.Equal("[Alpha ]", Assert.Single(page.Items));
        Assert.Equal(1L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task NativeReadFailureRemainsFirstWhenReaderAndCommandDisposalAlsoFail(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var primary = new IOException("native result-basis read");
        var readerCleanup = new InvalidOperationException("native result-basis reader cleanup");
        var commandCleanup = new InvalidOperationException("native result-basis command cleanup");
        var native = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        native.Transaction = transaction.GetDbTransaction();
        native.CommandText = "SELECT 1";
        var command = new NativeFaultCommand(native, primary, readerCleanup, commandCleanup);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var value in GraphResultBasisCommand.StreamAsync(
                () => command,
                static _ => { },
                static reader => reader.GetInt32(0),
                static () => { },
                token))
            {
                _ = value;
            }
        });

        var usable = await host
            .Database
            .SqlQueryRaw<int>("SELECT 1 AS Value")
            .SingleAsync(token);

        // Assert
        // WHY: AggregateException.Flatten uses breadth-first order and moves the outer command
        // cleanup before the nested original pair. Assert the actual chronological ownership tree.
        var failures = Assert.IsType<AggregateException>(failure)
            .InnerExceptions;

        Assert.Equal(2, failures.Count);
        var originalAndReader = Assert.IsType<AggregateException>(failures[0])
            .InnerExceptions;

        Assert.Collection(
            originalAndReader,
            error => Assert.Same(primary, error),
            error => Assert.Same(readerCleanup, error));

        Assert.Same(commandCleanup, failures[1]);
        Assert.True(command.InnerDisposed);
        Assert.True(command.Reader!.InnerDisposed);
        Assert.Equal(1, usable);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task<bool> BasisQualifiesAsync<T>(
        GraphQuery<T> query,
        CancellationToken token
    )
    {
        await using var read = new GraphQueryReadContext(query.Plan.Options, token, SetQueryOperation.Page);
        var relation = await query.OpenAsync(read, token);
        var basis = await GraphQueryPageBasis<T>.TryOpenAsync(relation, read, token);

        return basis is not null;
    }

    /// <summary>Has a native decimal domain wider than the Host materialization type.</summary>
    public sealed class WideOutputHost
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the selected CLR decimal value.</summary>
        public decimal Amount { get; set; }
    }

    /// <summary>Exercises actual native VIRTUAL and STORED output carriers.</summary>
    public sealed class GeneratedOutputHost
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the server-generated output value.</summary>
        public long Generated { get; set; }
    }

    /// <summary>Owns an output-only native filter independently of the graph's stable node source.</summary>
    public sealed class VolatileOutputHost
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }
    }
}
