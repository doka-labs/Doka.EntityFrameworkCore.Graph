namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderNodeIndexTests
{
    /// <summary>Native text collation governs database ordering and lookup, independently of CLR culture.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task KeysAsync_PersistentTextOrderAndEquality_MatchNativeHostQueries(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<TextContext>(options => new TextContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Add(new Instance { Id = 1 });
        host.AddRange(
            new TextNode
            {
                Id = 1,
                GraphId = 1,
                Name = "z",
            },
            new TextNode
            {
                Id = 2,
                GraphId = 1,
                Name = "Z",
            },
            new TextNode
            {
                Id = 3,
                GraphId = 1,
                Name = "a",
            },
            new TextNode
            {
                Id = 4,
                GraphId = 1,
                Name = "A",
            },
            new TextNode
            {
                Id = 5,
                GraphId = 1,
                Name = "\u00E4",
            },
            new TextNode
            {
                Id = 6,
                GraphId = 1,
                Name = "\u00DF",
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        using var index = await host
            .Graph<IndexGraph>()
            .InGraph(1)
            .OrderedIndex<string>("names")
            .RefreshAsync(cancellationToken);

        var expected = await host
            .Set<TextNode>()
            .OrderBy(row => row.Name)
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var expectedEqual = await host
            .Set<TextNode>()
            .Where(row => row.Name == "a")
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        // Act
        var actual = await KeysAsync(index.Enumerate(false), static row => row.Reference.Key, cancellationToken);
        var equal = await KeysAsync(index.Find("a"), static row => row.Reference.Key, cancellationToken);
        var reverse = await KeysAsync(index.Enumerate(true), static row => row.Reference.Key, cancellationToken);
        var minimum = await index.MinimumAsync(cancellationToken);
        var maximum = await index.MaximumAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, actual);
        Assert.Equal(expectedEqual, equal);
        Assert.Equal(expected.Reverse(), reverse);
        Assert.Equal(expected[0], minimum?.Reference.Key);
        Assert.Equal(expected[^1], maximum?.Reference.Key);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>An unconfigured graph adds no index storage or commands to reads and Host saves.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ContainsNodeAsync_UnconfiguredGraph_HasNoIndexStorageOrIndexIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var observation = new CommandObservation();
        await using var host = database.CreateContext<PlainContext>(options => new PlainContext(
            new DbContextOptionsBuilder<PlainContext>(options).AddInterceptors(observation)
                .Options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Add(new Instance { Id = 1 });
        host.Add(
            new Node
            {
                Id = 1,
                GraphId = 1,
                X = 1,
                Y = 1,
                Active = true,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        observation.Commands.Clear();

        // Act
        var exists = await host
            .Graph<PlainGraph>()
            .InGraph(1)
            .ContainsNodeAsync(1L, cancellationToken);

        var node = await host
            .Set<Node>()
            .SingleAsync(cancellationToken);

        node.X = 2;
        await host.SaveChangesAsync(cancellationToken);

        // Assert
        Assert.True(exists);

        // WHY: Existing graph workspace metadata is independent of optional node-index ownership.
        Assert.DoesNotContain(host.Model.GetEntityTypes(), entity => entity.FindProperty("IndexSlot") is not null);
        Assert.NotEmpty(observation.Commands);
        Assert.DoesNotContain(
            observation.Commands,
            command =>
                command.Contains("Generation", StringComparison.OrdinalIgnoreCase)
                || command.Contains("Revision", StringComparison.OrdinalIgnoreCase)
                || command.Contains("IndexSlot", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Supplies a native collated text column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextNode
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the complete node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the text sort key.</summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>Maps an actual native text order without requesting a managed collation emulation.</summary>
    public sealed class TextContext : DbContext
    {
        /// <summary>Uses the selected native provider fixture.</summary>
        public TextContext(
            DbContextOptions<TextContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Instance>()
                .ToTable("TextInstances")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Instance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var nodes = modelBuilder
                .Entity<TextNode>()
                .ToTable("TextNodes");

            nodes.HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var collation = Database.ProviderName switch
            {
                "Microsoft.EntityFrameworkCore.Sqlite" => "NOCASE",
                "Npgsql.EntityFrameworkCore.PostgreSQL" => "C",
                _ => "Latin1_General_100_CI_AS_SC",
            };

            // WHY: Native equality/order is checked against the same mapped Host column, including folded ties.
            nodes
                .Property(row => row.Name)
                .UseCollation(collation)
                .HasMaxLength(120);

            modelBuilder.HasGraph<IndexGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<TextNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .HasOrderedIndex<string>(
                        "names",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Name)));
            });
        }
    }

    /// <summary>Identifies an ordinary graph with no optional node indexes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PlainGraph : GraphAccess<int, long>;

    /// <summary>Leaves the ordinary graph model and SaveChanges path independent of optional indexes.</summary>
    public sealed class PlainContext : DbContext
    {
        /// <summary>Uses the selected native provider and observation interceptor.</summary>
        public PlainContext(
            DbContextOptions<PlainContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Instance>()
                .ToTable("PlainInstances")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Instance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var nodes = modelBuilder
                .Entity<Node>()
                .ToTable("PlainNodes");

            nodes.HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            modelBuilder.HasGraph<PlainGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));
            });
        }
    }

    private sealed class CommandObservation : DbCommandInterceptor
    {
        internal List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add(command.CommandText);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }
}
