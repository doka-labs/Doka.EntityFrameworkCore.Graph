namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderResultLookupTests
{
    /// <summary>Each selected PostgreSQL profile with each source key drift, temporary and installed.</summary>
    public static TheoryData<string, string, bool> PostgresSourceDriftCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            foreach (var target in ProviderPostgresWriterTransactionTests.PostgresTargets)
            {
                foreach (var drift in new[] { "source-width", "source-collation", "source-type" })
                {
                    cases.Add(target.Data, drift, false);
                    cases.Add(target.Data, drift, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Finds the fixed-key access path of a scalar integer key.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_LongKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => (long)index,
            1,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Finds the fixed-key access path of a GUID key.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_GuidKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new Guid(index, 0, 0, new byte[8]),
            1,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Finds the fixed-key access path of a converted text key.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_TextKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupTextKey("key-" + index),
            1,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Finds the fixed-key access path of a two-component key.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_CompositeKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupCompositeKey(17L, new Guid(index, 0, 0, new byte[8])),
            2,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Preserves wide identities with long common prefixes without a lookup index.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_WideKey_PreservesWideIdentitiesWithLongCommonPrefixes(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new string('x', 5000) + index,
            0,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>
    /// Rejects native text-key index drift before publishing a result root and releases operation rows.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(DriftCases))]
    public async Task ReachableFrom_InstalledTextKeyIndexDrift_IsRejectedBeforePublication(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupTextKey("key-" + index),
            1,
            true,
            drift,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));
        var installedRows = await InstalledRowsAsync(lookup.Host, cancellationToken);

        // Assert
        AssertDriftRejected(lookup, failure, installedRows);
    }

    /// <summary>
    /// Rejects a reordered composite-key index before publishing a result root and releases operation rows.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(OrderDriftCases))]
    public async Task ReachableFrom_InstalledCompositeKeyOrderDrift_IsRejectedBeforePublication(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupCompositeKey(17L, new Guid(index, 0, 0, new byte[8])),
            2,
            true,
            "order",
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));
        var installedRows = await InstalledRowsAsync(lookup.Host, cancellationToken);

        // Assert
        AssertDriftRejected(lookup, failure, installedRows);
    }

    /// <summary>
    /// Rejects a SQLite expression index or a differently collated key part before publishing a result root.
    /// </summary>
    [Theory]
    [InlineData("expression")]
    [InlineData("rtrim")]
    public async Task ReachableFrom_InstalledSqliteKeyPartDrift_IsRejectedBeforePublication(
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            "sqlite",
            static index => new LookupTextKey("key-" + index),
            1,
            true,
            drift,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));
        var installedRows = await InstalledRowsAsync(lookup.Host, cancellationToken);

        // Assert
        AssertDriftRejected(lookup, failure, installedRows);
    }

    /// <summary>SQLite collation names are ASCII case-insensitive, so a lowercase spelling keeps the lookup.</summary>
    [Fact]
    public async Task ReachableFrom_InstalledSqliteLowercaseCollation_FindsTheOwnedLookup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            "sqlite",
            static index => new LookupTextKey("key-" + index),
            1,
            true,
            "lowercase",
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>
    /// A source key column whose native collation or affinity differs from the model cannot seed a lookup workspace.
    /// </summary>
    [Theory]
    [InlineData("source-collation", false)]
    [InlineData("source-collation", true)]
    [InlineData("source-affinity", false)]
    [InlineData("source-affinity", true)]
    public async Task ReachableFrom_SqliteSourceKeyDomainDrift_IsRejectedBeforeAnyResult(
        string drift,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            "sqlite",
            static index => new LookupTextKey("key-" + index),
            1,
            installed,
            drift,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);
        Assert.Contains("lossless equality domain", rejection.Message, StringComparison.Ordinal);
        Assert.False(lookup.Probe.ObservedResult);
    }

    /// <summary>
    /// A PostgreSQL source key column whose native width, collation or type differs from the model cannot seed a
    /// lookup.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresSourceDriftCases))]
    public async Task ReachableFrom_PostgresSourceKeyDomainDrift_IsRejectedBeforeAnyResult(
        string target,
        string drift,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupTextKey("key-" + index),
            1,
            installed,
            drift,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);
        Assert.Contains("lossless equality domain", rejection.Message, StringComparison.Ordinal);
        Assert.False(lookup.Probe.ObservedResult);
    }
}
