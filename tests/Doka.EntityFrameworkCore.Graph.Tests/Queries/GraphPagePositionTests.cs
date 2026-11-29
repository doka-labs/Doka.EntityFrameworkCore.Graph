namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphPagePositionTests
{
    [Fact]
    public void Import_Position_RoundtripOwnsHiddenValuesAndExportBytes()
    {
        // Arrange
        var binary = new byte[] { 1, 2, 3 };
        var position = new GraphPagePosition("query:order", ["Alex", long.MaxValue, decimal.MaxValue, binary, null]);
        binary[0] = 99;
        var first = position.Export();
        var imported = GraphPagePosition.Import(
            first,
            "query:order",
            [typeof(string), typeof(long), typeof(decimal), typeof(byte[]), typeof(string)]);

        first[0] = 0;

        // Act
        var result = GraphPagePosition.Import(
            imported.Export(),
            "query:order",
            [typeof(string), typeof(long), typeof(decimal), typeof(byte[]), typeof(string)]);

        // Assert
        Assert.Equal("Alex", result.Values[0]);
        Assert.Equal(long.MaxValue, result.Values[1]);
        Assert.Equal(decimal.MaxValue, result.Values[2]);
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(result.Values[3]));
        Assert.Null(result.Values[4]);
    }

    [Theory]
    [InlineData("[\"doka-graph-position\",2,\"query:order\",[]]")]
    [InlineData("[\"doka-graph-position\",1,\"other:order\",[]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[[\"string\",\"wrong\"]]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[[\"i64\",\"1\"],[\"i64\",\"2\"]]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[[\"null\",null]]]")]
    public void Import_Import_RejectsIncompatibleEnvelopesAndOrderComponents(
        string json
    )
    {
        // Arrange
        var bytes = Encoding.UTF8.GetBytes(json);

        // Act
        var failure = Record.Exception(() => GraphPagePosition.Import(bytes, "query:order", [typeof(long)]));

        // Assert
        Assert.IsType<FormatException>(failure);
    }

    [Fact]
    public void Import_Import_RejectsOversizedInputBeforeParsing()
    {
        // Arrange
        var bytes = new byte[GraphPagePosition.MaximumEncodedBytes + 1];

        // Act
        var failure = Record.Exception(() => GraphPagePosition.Import(bytes, "query", []));

        // Assert
        Assert.IsType<FormatException>(failure);
    }

    [Fact]
    public void PositionAt_HostShortenedPage_UsesItsActualOutputBoundary()
    {
        // Arrange
        var positions = new[]
        {
            new GraphPagePosition("query:order", [10L]),
            new GraphPagePosition("query:order", [20L]),
            new GraphPagePosition("query:order", [30L]),
        };

        var page = new GraphPage<string>(["same", "same", "same"], 83, positions);

        // Act
        var boundary = page.PositionAt(1);

        // Assert
        Assert.Equal(20L, boundary.Values[0]);
        Assert.Same(positions[0], page.Before);
        Assert.Same(positions[2], page.After);
        Assert.Equal(83, page.TotalCount);
    }

    [Fact]
    public void Constructor_PageProofWithUnknownRequestedCount_IsIncompleteAndHasNoInventedTotal()
    {
        // Arrange
        var page = new GraphPage<string>(["candidate"], null, [new GraphPagePosition("query:order", [1L])]);

        // Act
        var result = new GraphPageExploration<string>(page.Items, page, true, null, GraphStopReason.TransitionLimit);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Same(page, result.ProvenPage);
        Assert.Same(page.Items, result.Candidates);
        Assert.Null(result.ProvenTotalCount);
        Assert.Null(
            Assert.IsType<GraphPage<string>>(result.ProvenPage)
                .TotalCount);
    }

    [Fact]
    public void Constructor_IndependentlyProvedCount_DoesNotInventAnOrderedPage()
    {
        // Arrange
        string[] candidates = ["candidate"];

        // Act
        var result = new GraphPageExploration<string>(candidates, null, true, 83, GraphStopReason.TransitionLimit);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Null(result.ProvenPage);
        Assert.Equal(83, result.ProvenTotalCount);
        Assert.Equal(candidates, result.Candidates);
    }

    [Fact]
    public void Constructor_CompletePageAndCountProofs_MustAgree()
    {
        // Arrange
        var page = new GraphPage<string>([], null, []);

        // Act
        var failure = Record.Exception(() => new GraphPageExploration<string>(
            [],
            page,
            true,
            83,
            GraphStopReason.Completed));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Fact]
    public void Create_QueryPositionBinding_IncludesStableScalarStaticFieldValues()
    {
        // Arrange
        StaticInput.Limit = 7;
        Expression<Func<long, bool>> condition = value => value < StaticInput.Limit;
        var original = GraphQueryFingerprint.Create("definition/store/instance/view", [condition], []);

        // Act
        StaticInput.Limit = 8;
        var changed = GraphQueryFingerprint.Create("definition/store/instance/view", [condition], []);

        // Assert
        Assert.NotEqual(original, changed);
    }

    [Fact]
    public void Create_QueryPositionBinding_RejectsUnknownStaticObjectContent()
    {
        // Arrange
        Expression<Func<object>> condition = () => StaticInput.Unsupported;

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create(
            "definition/store/instance/view",
            [condition],
            []));

        // Assert
        Assert.IsType<FormatException>(failure);
    }

    [Theory]
    [InlineData("assignment")]
    [InlineData("list")]
    [InlineData("nested")]
    public void Create_QueryBinding_PreservesMemberInitializationDestinations(
        string shape
    )
    {
        // Arrange
        var pair = BindingShapes(shape);

        // Act
        var first = GraphQueryFingerprint.Create("definition", [pair.First], []);
        var second = GraphQueryFingerprint.Create("definition", [pair.Second], []);

        // Assert
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Create_QueryBinding_RejectsUnknownObjectsWithoutInvokingTheirGetters()
    {
        // Arrange
        var input = new OpaqueInput();
        var expression = Expression.Lambda(Expression.Constant(input));

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create("definition", [expression], []));

        // Assert
        Assert.IsType<FormatException>(failure);
        Assert.Equal(0, input.GetterReads);
    }

    [Fact]
    public void Create_QueryBinding_RejectsCustomEnumerationBeforeItsFirstMove()
    {
        // Arrange
        var input = new ThrowingSequence();
        Expression<Func<IEnumerable<long>>> expression = () => input;

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create("definition", [expression], []));

        // Assert
        Assert.IsType<FormatException>(failure);
        Assert.Equal(0, input.Moves);
    }

    [Fact]
    public async Task ImportPosition_UnsupportedQueryBinding_FailsImportAndOffsetPageBeforeOpen()
    {
        // Arrange
        var rows = new long[] { 1 }.AsQueryable();
        Expression<Func<long, long>> key = row => row;
        var relation = GraphQueryRelation.Create(rows, key, [new GraphQueryOrder(key, false)]);
        var input = new ThrowingSequence();
        Expression<Func<IEnumerable<long>>> expression = () => input;
        var opens = 0;
        var plan = new GraphQueryPlan<long>(
            new GraphQueryOptions(),
            relation,
            rows.Provider,
            "unsupported-binding",
            [expression],
            () => { },
            _ => GraphSupport.Supported,
            (_, _) =>
            {
                opens++;

                return ValueTask.FromResult(relation);
            },
            describe: () => relation);

        var query = new GraphQuery<long>(plan);

        // Act
        var import = Record.Exception(() => query.ImportPosition(ReadOnlyMemory<byte>.Empty));
        var page = await Record.ExceptionAsync(() => query.ToPageAsync(
            new GraphPageRequest.Offset(0, 1),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(import)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(page)
                .Reason);

        Assert.Equal(0, opens);
        Assert.Equal(0, input.Moves);
    }

    [Fact]
    public void Create_QueryBinding_RejectsCapturedHostQueryWithoutDatabaseIo()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => model
            .Entity<BindingHost>()
            .HasKey(row => row.Id));

        var hosts = context.Set<BindingHost>();
        Expression<Func<long, bool>> expression = value => hosts.Any(row => row.Id == value);

        // Act
        var failure = Record.Exception(() => GraphQueryFingerprint.Create("definition", [expression], []));

        // Assert
        Assert.IsType<FormatException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void Create_QueryBinding_PreservesClosedCollectionsAndIgnoresHashsetInsertionOrder()
    {
        // Arrange
        IEnumerable<long> input = new HashSet<long>
        {
            1,
            long.MaxValue,
        };

        // WHY: The same expression is fingerprinted before and after replacing its source to verify live value capture.
        // ReSharper disable once AccessToModifiedClosure
        Expression<Func<IEnumerable<long>>> expression = () => input;
        var original = GraphQueryFingerprint.Create("definition", [expression], []);
        object[] sequences =
        [
            new[] { 1, long.MaxValue }, new List<long>
            {
                1,
                long.MaxValue,
            },
        ];

        // Act
        input = new HashSet<long>
        {
            long.MaxValue,
            1,
        };

        var reordered = GraphQueryFingerprint.Create("definition", [expression], []);
        var hashes = sequences
            .Select(sequence => GraphQueryFingerprint.Create(
                "definition",
                [Expression.Lambda(Expression.Constant(sequence))],
                []))
            .ToArray();

        // Assert
        Assert.Equal(original, reordered);
        Assert.All(hashes, Assert.NotEmpty);
    }

    [Fact]
    public void GraphPagePosition_ProofFreeFixedInstancePositionBinding_UsesItsClosedLiteralWithoutNativeProofFacts()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<BindingHost>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<FixedBindingEdge>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.From,
                    row.To,
                });

            model.HasGraph<FixedBindingGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(7);

                graph.Nodes<BindingHost>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<FixedBindingEdge>(edge => edge
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To));
            });
        });

        var descriptor = OfflineModelFixture.Descriptor<FixedBindingGraph>(context);
        var query = context
            .Graph<FixedBindingGraph>()
            .InGraph(7)
            .Structural()
            .Nodes;

        // Act
        var binding = query.Plan.RootPositionBinding;

        // Assert
        Assert.Null(descriptor.NativeFacts?.FixedInstanceKey);
        Assert.NotEmpty(binding);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static (LambdaExpression First, LambdaExpression Second) BindingShapes(
        string shape
    ) => shape switch
    {
        "assignment" => (value => new BindingDto { A = value },
            (Expression<Func<long, BindingDto>>)(value => new BindingDto { B = value })),
        "list" => ((Expression<Func<long, BindingDto>>)(value => new BindingDto { Left = { value } }),
            (Expression<Func<long, BindingDto>>)(value => new BindingDto { Right = { value } })),
        "nested" => ((Expression<Func<long, BindingDto>>)(value => new BindingDto { First = { A = value } }),
            (Expression<Func<long, BindingDto>>)(value => new BindingDto { Second = { A = value } })),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    private sealed class BindingDto
    {
        public BindingHost First { get; } = new();

        public BindingHost Second { get; } = new();

        // WHY: The tests build member bindings to these members and inspect the expressions, not the values.
        // ReSharper disable UnusedAutoPropertyAccessor.Local
        // ReSharper disable CollectionNeverQueried.Local
        public long A { get; init; }
        public long B { get; init; }
        public List<long> Left { get; } = [];

        public List<long> Right { get; } = [];

        // ReSharper restore CollectionNeverQueried.Local
        // ReSharper restore UnusedAutoPropertyAccessor.Local
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BindingHost
    {
        public long Id { get; set; }
        public long A { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedBindingGraph : GraphAccess<int, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FixedBindingEdge
    {
        public long From { get; set; }
        public long To { get; set; }
    }

    private sealed class OpaqueInput
    {
        internal int GetterReads { get; private set; }

        // WHY: The test asserts that Graph never reads this getter.
        // ReSharper disable once UnusedMember.Local
        public int Value
        {
            get
            {
                GetterReads++;

                throw new InvalidOperationException("An opaque binding getter must never execute.");
            }
        }
    }

    private sealed class ThrowingSequence : IEnumerable<long>
    {
        internal int Moves { get; private set; }

        public IEnumerator<long> GetEnumerator()
        {
            Moves++;
            throw new InvalidOperationException("A deferred binding sequence must never execute.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static class StaticInput
    {
        internal static long Limit;
        internal static readonly object Unsupported = new();
    }
}
