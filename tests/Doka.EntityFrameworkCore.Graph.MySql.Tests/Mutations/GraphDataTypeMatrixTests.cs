namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Writes and compares node data across the native MySQL column types Graph reads back.</summary>
public sealed class GraphDataTypeMatrixTests
{
    private static readonly GraphData<WideValues> s_data = new("type.matrix");
    private readonly GraphDatabaseFixture _fixture;

    public GraphDataTypeMatrixTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// A node added with values of every mapped column type is found again with the same values, and a change in any
    /// single column is a data conflict that leaves the stored row unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public async Task EnsureAsync_WideTypedNodeData_ComparesEveryNativeType(
        string target,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `WideInstances` (`Id`) VALUES (7)", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<WideGraph>()
            .InGraph(7L)
            .Mutations();

        var original = Original();
        await writer.AddNodeAsync(1L, s_data, original, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .WithData(s_data)
            .EnsureAsync(Change(original, change), cancellationToken));

        var stored = await context
            .Set<WideNode>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        if (change is "none")
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.DataConflict,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }

        Assert.Equivalent(original, Read(stored), strict: true);
    }

    public static TheoryData<string, string> Changes()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var change in new[]
                {
                    "none",
                    "signed-byte",
                    "byte",
                    "short",
                    "unsigned-short",
                    "medium",
                    "unsigned-int",
                    "long",
                    "unsigned-long",
                    "decimal",
                    "single",
                    "double",
                    "date-time",
                    "date",
                    "time",
                    "duration",
                    "text",
                    "long-text",
                    "bytes",
                    "blob",
                    "flag",
                    "guid",
                })
            {
                cases.Add(target, change);
            }
        }

        return cases;
    }

    private static WideValues Original() => new(
        -5,
        250,
        -30000,
        65000,
        8000000,
        4000000000,
        -9000000000000000000,
        18000000000000000000,
        12345.6789m,
        1.5f,
        2.25d,
        new DateTime(
            2026,
            11,
            2,
            10,
            30,
            15,
            123,
            DateTimeKind.Unspecified).AddTicks(4560),
        new DateOnly(2026, 11, 2),
        new TimeOnly(10, 30, 15),
        TimeSpan.FromHours(30),
        "value",
        "long value",
        [1, 2, 3],
        [4, 5, 6, 7],
        true,
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"));

    private static WideValues Change(
        WideValues values,
        string change
    ) => change switch
    {
        "none" => values,
        "signed-byte" => values with { Tilt = -6 },
        "byte" => values with { Level = 251 },
        "short" => values with { Delta = -29999 },
        "unsigned-short" => values with { Port = 65001 },
        "medium" => values with { Medium = 8000001 },
        "unsigned-int" => values with { Count = 4000000001 },
        "long" => values with { Balance = -8999999999999999999 },
        "unsigned-long" => values with { Total = 18000000000000000001 },
        "decimal" => values with { Amount = 12345.6788m },
        "single" => values with { Ratio = 1.75f },
        "double" => values with { Weight = 2.5d },
        "date-time" => values with { Stamp = values.Stamp.AddSeconds(1) },
        "date" => values with { Day = values.Day.AddDays(1) },
        "time" => values with { Clock = values.Clock.AddMinutes(1) },
        "duration" => values with { Span = values.Span.Add(TimeSpan.FromSeconds(1)) },
        "text" => values with { Name = "other" },
        "long-text" => values with { Note = "other long value" },
        "bytes" => values with { Token = [1, 2, 4] },
        "blob" => values with { Image = [4, 5, 6, 8] },
        "flag" => values with { Active = false },
        "guid" => values with { Uid = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7") },
        _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
    };

    private static WideValues Read(
        WideNode row
    ) => new(
        row.Tilt,
        row.Level,
        row.Delta,
        row.Port,
        row.Medium,
        row.Count,
        row.Balance,
        row.Total,
        row.Amount,
        row.Ratio,
        row.Weight,
        row.Stamp,
        row.Day,
        row.Clock,
        row.Span,
        row.Name,
        row.Note,
        row.Token,
        row.Image,
        row.Active,
        row.Uid);

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<WideInstance>()
            .ToTable("WideInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WideInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<WideNode>()
            .ToTable("WideNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.Medium)
            .HasColumnType("mediumint");

        node
            .Property(row => row.Amount)
            .HasPrecision(18, 4);

        node
            .Property(row => row.Stamp)
            .HasColumnType("datetime(6)");

        node
            .Property(row => row.Name)
            .HasMaxLength(32);

        node
            .Property(row => row.Note)
            .HasColumnType("longtext");

        node
            .Property(row => row.Token)
            .HasColumnType("varbinary(16)");

        node
            .Property(row => row.Image)
            .HasColumnType("blob");

        model.HasGraph<WideGraph>(graph =>
        {
            graph
                .HasIdentity("data.type.matrix")
                .IsDirected();

            graph.Instances<WideInstance>(source => source
                .HasGraphKey(row => row.Id)
                .GraphOwned());

            graph.Nodes<WideNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasData(
                    s_data,
                    data => data
                        .Map(value => value.Tilt, row => row.Tilt)
                        .Map(value => value.Level, row => row.Level)
                        .Map(value => value.Delta, row => row.Delta)
                        .Map(value => value.Port, row => row.Port)
                        .Map(value => value.Medium, row => row.Medium)
                        .Map(value => value.Count, row => row.Count)
                        .Map(value => value.Balance, row => row.Balance)
                        .Map(value => value.Total, row => row.Total)
                        .Map(value => value.Amount, row => row.Amount)
                        .Map(value => value.Ratio, row => row.Ratio)
                        .Map(value => value.Weight, row => row.Weight)
                        .Map(value => value.Stamp, row => row.Stamp)
                        .Map(value => value.Day, row => row.Day)
                        .Map(value => value.Clock, row => row.Clock)
                        .Map(value => value.Span, row => row.Span)
                        .Map(value => value.Name, row => row.Name)
                        .Map(value => value.Note, row => row.Note)
                        .Map(value => value.Token, row => row.Token)
                        .Map(value => value.Image, row => row.Image)
                        .Map(value => value.Active, row => row.Active)
                        .Map(value => value.Uid, row => row.Uid)));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed record WideValues(
        sbyte Tilt,
        byte Level,
        short Delta,
        ushort Port,
        int Medium,
        uint Count,
        long Balance,
        ulong Total,
        decimal Amount,
        float Ratio,
        double Weight,
        DateTime Stamp,
        DateOnly Day,
        TimeOnly Clock,
        TimeSpan Span,
        string Name,
        string Note,
        byte[] Token,
        byte[] Image,
        bool Active,
        Guid Uid
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public sbyte Tilt { get; set; }
        public byte Level { get; set; }
        public short Delta { get; set; }
        public ushort Port { get; set; }
        public int Medium { get; set; }
        public uint Count { get; set; }
        public long Balance { get; set; }
        public ulong Total { get; set; }
        public decimal Amount { get; set; }
        public float Ratio { get; set; }
        public double Weight { get; set; }
        public DateTime Stamp { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
        public TimeSpan Span { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
        public byte[] Token { get; set; } = [];
        public byte[] Image { get; set; } = [];
        public bool Active { get; set; }
        public Guid Uid { get; set; }
    }
}
