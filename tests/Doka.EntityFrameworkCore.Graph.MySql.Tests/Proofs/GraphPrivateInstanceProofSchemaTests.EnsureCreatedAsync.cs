namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    [Theory]
    [MemberData(nameof(FiniteModeCases))]
    public async Task EnsureCreatedAsync_PreparedSchemaWrites_PreserveFiniteValuesAcrossLiteralModesAndDomains(
        string target,
        bool noEscapes,
        string profile,
        string first,
        string second,
        string left,
        string right,
        int capacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = await OpenFiniteContextAsync(database, noEscapes, first, second, cancellationToken);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var mode = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        mode.CommandText = "SELECT @@SESSION.sql_mode";
        var activeModes = await mode.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native session did not return its SQL mode.");

        var serverNoEscapes = activeModes
            .Split(',')
            .Contains("NO_BACKSLASH_ESCAPES", StringComparer.OrdinalIgnoreCase);

        var driverNoEscapes = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString).NoBackslashEscapes;

        // Act
        await InsertRangeAsync(context, 0, left, operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, right, operationCancellationToken: cancellationToken);
        var observed = await ObserveFiniteProofAsync(context, cancellationToken);
        _output.WriteLine(
            "Profile={0}; NoBackslashEscapes={1}; Stored=[{2}]; Equality={3}/{4}",
            profile,
            noEscapes,
            string.Join("]/[", observed.Values),
            observed.SourceEquality,
            observed.StoredEquality);

        // Assert
        Assert.Equal(noEscapes, serverNoEscapes);
        Assert.Equal(noEscapes, driverNoEscapes);
        Assert.Equal(left, observed.FirstSource);
        Assert.Equal(right, observed.SecondSource);
        Assert.Equal(new[] { left, right }, observed.Values);
        Assert.Equal(observed.SourceEquality, observed.StoredEquality);
        Assert.Equal("varchar", observed.DataType);
        Assert.Equal(capacity, observed.Capacity);
        Assert.Equal(
            profile switch
            {
                "inline-charset" => "latin1_bin",
                "inline-bin" => "utf8mb4_bin",
                _ => "utf8mb4_unicode_ci",
            },
            observed.Collation);
    }

    /// <summary>Rejects an ENUM label beyond MySQL's native label limit before any schema row is written.</summary>

    // WHY: A MariaDB-only target selection has no MySQL case; xUnit then skips the theory instead of failing it.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(OversizedFiniteLabelCases))]
    public async Task EnsureCreatedAsync_OversizedFiniteLabel_RejectsTheSchema(
        string target,
        bool noEscapes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = await OpenFiniteContextAsync(
            database,
            noEscapes,
            $$"""enum('{{new string('a', CompleteKeyLabelLength)}}')""",
            "enum('b')",
            cancellationToken);

        // Act
        var unsupported = await Record.ExceptionAsync(async () =>
            await context.Database.EnsureCreatedAsync(cancellationToken));

        // Assert
        var native = Assert.IsType<MySqlException>(unsupported);
        Assert.Contains("Too long enumeration/set value", native.Message, StringComparison.Ordinal);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
