namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Decodes the identity of a transported node version into each key component's provider domain and rejects values
/// outside it.
/// </summary>
public sealed class GraphVersionWireDomainTests
{
    private static readonly WireKey s_key = new(7, true, 'a');
    private readonly GraphDatabaseFixture _fixture;

    public GraphVersionWireDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// The exported version of a node whose key has byte, bool and char components imports back and
    /// guards a write; date and time components cannot carry private proofs, because the proof key must be a seekable
    /// native store key. Replacing one component value by one outside its provider domain is rejected.
    /// </summary>
    [Theory]
    [MemberData(nameof(Forgeries))]
    public async Task ImportNodeVersion_ComponentValue_DecodesOnlyItsProviderDomain(
        string target,
        string component,
        string forgery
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

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WireNodes` (`Id`,`Small`,`Flag`,`Letter`) VALUES (1,7,1,'a')",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<WireGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer
            .Node(s_key)
            .ReadVersionAsync(cancellationToken);

        var state = before.State;
        var identity = state.LogicalIdentity[0];
        Assert.Single(identity.Values, field => field.Property.EndsWith(":" + component, StringComparison.Ordinal));
        var values = identity
            .Values
            .Select(field => field.Property.EndsWith(":" + component, StringComparison.Ordinal)
                ? field with { Value = Forge(forgery, field.Value) }
                : field)
            .ToArray();

        var transported = new GraphNodeVersion<long, WireKey>(
                new GraphVersionState(
                    state.Role,
                    state.Domain,
                    state.Graph,
                    state.Source,
                    state.Address,
                    state.Version,
                    state.Incarnation,
                    state.InstanceIncarnation,
                    [identity with { Values = values }],
                    state.Kind),
                before.Graph,
                s_key)
            .Export();

        // Act
        var failure = await Record.ExceptionAsync(async () => await writer
            .Node(s_key)
            .IfVersion(writer.ImportNodeVersion(transported))
            .EnsureAsync(cancellationToken));

        // Assert
        if (forgery is "same")
        {
            Assert.Null(failure);
        }
        else
        {
            var query = Assert.IsType<GraphQueryException>(failure);
            Assert.Equal(GraphQueryFailureReason.InvalidRequest, query.Reason);
            Assert.Equal(
                "The transported native coordinate is outside its declared closed provider representation.",
                query.Message);
        }

        Assert.Equal(
            1,
            await host
                .Set<WireNode>()
                .CountAsync(cancellationToken));
    }

    public static TheoryData<string, string, string> Forgeries()
    {
        var cases = new TheoryData<string, string, string>();
        (string Component, string Forgery)[] rows =
        [
            ("Small", "same"),
            ("Small", "overflow"),
            ("Small", "text"),
            ("Flag", "two"),
            ("Letter", "two-letters"),
        ];

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var (component, forgery) in rows)
            {
                cases.Add(target, component, forgery);
            }
        }

        return cases;
    }

    private static object? Forge(
        string forgery,
        object? value
    ) => forgery switch
    {
        "same" => value,
        "overflow" => 300L,
        "text" => "7",
        "two" => 2L,
        "two-letters" => "ab",
        _ => throw new ArgumentOutOfRangeException(nameof(forgery), forgery, null),
    };

    private static void Configure(
        ModelBuilder model
    )
    {
        var node = model
            .Entity<WireNode>()
            .ToTable("WireNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        node.HasAlternateKey(row => new
        {
            row.Small,
            row.Flag,
            row.Letter,
        });

        node
            .Property(row => row.Letter)
            .HasColumnType("char(1)");

        var key = GraphKey.Components(
            (WireKey value) => new
            {
                value.Small,
                value.Flag,
                value.Letter,
            },
            parts => new WireKey(parts.Small, parts.Flag, parts.Letter));

        model.HasGraph<WireGraph>(graph =>
        {
            graph
                .HasIdentity("version.wire.domains")
                .IsDirected()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("WireInstanceProofs"));

            graph.HostNodes<WireNode>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Small,
                        row.Flag,
                        row.Letter,
                    })
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("WireNodeProofs")));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WireGraph : GraphAccess<long, WireKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed record WireKey(
        byte Small,
        bool Flag,
        char Letter
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WireNode
    {
        public long Id { get; set; }
        public byte Small { get; set; }
        public bool Flag { get; set; }
        public char Letter { get; set; }
    }
}
