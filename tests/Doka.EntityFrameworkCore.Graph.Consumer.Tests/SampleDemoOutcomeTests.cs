namespace Doka.Graph.Consumer.Tests;

/// <summary>Checks the actual console demo scenarios using the same entries called by each sample's Main.</summary>
public sealed class SampleDemoOutcomeTests
{
    private static readonly string[] s_scimOutput =
    [
        "Direct groups: Team A, Team B",
        "All groups: Engineering (inherited), Team A (direct), Team B (direct)",
        "Removed Alice -> Team A; Engineering remains reachable through Team B.",
        "Direct groups: Team B",
        "All groups: Engineering (inherited), Team B (direct)",
        "Journal entries in the same transaction: 2.",
        "After Host rollback:",
        "Direct groups: Team A, Team B",
        "All groups: Engineering (inherited), Team A (direct), Team B (direct)",
        "Persisted journal entries: 0.",
        "Tracked save with a write-set guard:",
        "Removed Alice -> Team A; Engineering remains reachable through Team B.",
        "Direct groups: Team B",
        "All groups: Engineering (inherited), Team B (direct)",
        "Journal entries in the same transaction: 2.",
        "Rejected: The save writes a row outside the approved SCIM write set.",
    ];

    private static readonly string[] s_familyOutput =
    [
        "Shared child's ancestors: First parent, Grandparent, Second parent",
        "Grandparent's distinct descendants: 3 (shared child counted once).",
        "Isolated person's ancestors: 0.",
        "Parents after removing one relation: 1.",
        "Parents after Host rollback: 2.",
    ];

    private static readonly string[] s_routingOutput =
    [
        "Cheapest route at 08:00 UTC: fare 0.30, 2 links.",
        "Earliest journey: arrival 08:04 UTC, 2 links.",
        "Closed link 12 for [08:00, 09:00) UTC; its identity and fare remain stored.",
        "Cheapest remaining route: fare 0.40, 1 links.",
        "Earliest remaining journey: arrival 08:10 UTC, 1 links.",
        "After setting link 13's fare: fare 0.25, 1 links.",
    ];

    private static readonly string[] s_indexOutput =
    [
        "Nearest to origin: 1",
        "Inclusive box [0,0]..[1,1]: 1, 3",
        "Priority: null first, duplicate priorities retained: 3, 1, 2",
        "Live nearest after moving point 1: 3",
        "Live priority after excluding point 2: 3, 1",
        "Fixed priority still contains the original points: 3, 1, 2",
        "Live nearest after Host rollback: 1",
        "Live priority after Host rollback: 3, 1, 2",
    ];

    private readonly ConsumerDatabaseFixture _fixture;

    /// <summary>Uses the assembly-owned server while each scenario receives its own schema.</summary>
    /// <param name="fixture">The shared consumer database fixture.</param>
    public SampleDemoOutcomeTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the same explicitly selected native profiles as the other public consumer tests.</summary>
    public static TheoryData<string> Targets => ScimMembershipConsumerTests.Targets;

    /// <summary>
    /// The real SCIM demo retains the alternative path and rolls back both membership and journal changes.
    /// </summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RunAsync_ScimDemo_PreservesAlternativePathAndRollsBackJournal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        // Act
        await ScimMembershipDemo.RunAsync(database.ConnectionString, database.Version, output, cancellationToken);
        await using var host = database.CreateContext();
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToArrayAsync(cancellationToken);

        var memberships = await host.Memberships.CountAsync(cancellationToken);
        var journal = await host.Journal.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(s_scimOutput, Lines(output));
        Assert.Equal(4, revisions.Length);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Equal(4, memberships);
        Assert.Equal(0, journal);
    }

    /// <summary>
    /// The real family demo deduplicates diamond ancestry and restores the removed parent on rollback.
    /// </summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RunAsync_FamilyDemo_CountsSharedChildOnceAndRestoresParentage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        // Act
        await FamilyTreeDemo.RunAsync(database.ConnectionString, database.Version, output, cancellationToken);
        await using var host = database.CreateContext<FamilyTreeContext>(options => new FamilyTreeContext(options));
        var people = await host.People.CountAsync(cancellationToken);
        var parentages = await host.Parentages.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(s_familyOutput, Lines(output));
        Assert.Equal(5, people);
        Assert.Equal(4, parentages);
    }

    /// <summary>
    /// The real routing demo reports exact changed optima while retaining the closed edge and its fare.
    /// </summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RunAsync_RoutingDemo_ReportsExactFaresAndChangedArrivals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        // Act
        await RoutingDemo.RunAsync(database.ConnectionString, database.Version, output, cancellationToken);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        var links = await host
            .Links
            .OrderBy(row => row.Id)
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(s_routingOutput, Lines(output));
        Assert.Equal(3, links.Length);
        Assert.Equal(12L, links[1].Id);
        Assert.Equal(0.20m, links[1].Fare);
        Assert.Equal(0.25m, links[2].Fare);
    }

    /// <summary>
    /// The real index demo preserves fixed readers while live readers follow changes and Host rollback.
    /// </summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RunAsync_IndexDemo_PreservesFixedResultsAndRestoresLiveResults(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        // Act
        await IndexDemo.RunAsync(database.ConnectionString, database.Version, output, cancellationToken);

        await using var host = database.CreateContext<IndexCatalogContext>(options => new IndexCatalogContext(options));

        var points = await host
            .Points
            .OrderBy(row => row.Id)
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(s_indexOutput, Lines(output));
        Assert.Equal(3, points.Length);
        Assert.Equal(0d, points[0].X);
        Assert.Equal(0d, points[0].Y);
        Assert.Equal(20L, points[0].Priority);
        Assert.True(points[1].Active);
        Assert.Null(points[2].Priority);
    }

    /// <summary>
    /// An already canceled demo never configures or opens a schema, even with an unusable connection.
    /// </summary>
    /// <param name="sample">The same sample entry selected by its actual Main method.</param>
    [Theory]
    [InlineData("scim")]
    [InlineData("family")]
    [InlineData("routing")]
    [InlineData("indexes")]
    public async Task RunAsync_AlreadyCanceled_DoesNotStartDatabaseWork(
        string sample
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        var version = MySqlServerVersion.Parse("12.3.3-MariaDB");

        // Act
        var failure = await Record.ExceptionAsync(() => sample switch
        {
            "scim" => ScimMembershipDemo.RunAsync(string.Empty, version, output, cancellation.Token),
            "family" => FamilyTreeDemo.RunAsync(string.Empty, version, output, cancellation.Token),
            "routing" => RoutingDemo.RunAsync(string.Empty, version, output, cancellation.Token),
            "indexes" => IndexDemo.RunAsync(string.Empty, version, output, cancellation.Token),
            _ => throw new InvalidOperationException("Unknown sample selection."),
        });

        // Assert
        var canceled = Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(string.Empty, output.ToString());
    }

    private static string[] Lines(
        StringWriter output
    ) => output
        .ToString()
        .Split(output.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
