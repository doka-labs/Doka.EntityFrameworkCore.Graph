namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeTemporaryDomainTests
{
    /// <summary>Records MariaDB's privilege requirement and MySQL's genuine unsupported TYPE OF syntax.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task ObserveFiniteAsync_TemporaryFiniteTypeof_ReportsNativeSyntaxOrPrivilegeBoundary(
        string target,
        bool noBackslashEscapes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var administrator = database.CreateContext();
        await administrator.Database.OpenConnectionAsync(cancellationToken);
        await using var account = await TemporaryAccount.CreateAsync(administrator, database.Name, cancellationToken);
        await using var connection = new MySqlConnection(account.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await SetModeAsync(connection, noBackslashEscapes, cancellationToken);
        var members = new[]
        {
            "a",
            "A",
            "q'uote",
            "back\\slash",
            "\U0001F642",
        };

        var labels = Enumerable
            .Range(1, 64)
            .Select(index => "s" + index.ToString(CultureInfo.InvariantCulture))
            .ToArray();

        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE `Finite` (`E`
            ENUM({{string.Join(",", members.Select(member => Literal(member, noBackslashEscapes)))}})
            CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL,`S`
            SET({{string.Join(",", labels.Select(member => Literal(member, noBackslashEscapes)))}})
            CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL) ENGINE=InnoDB
            """,
            cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        List<string> enumActual = [];
        List<string> setActual = [];

        // Act
        var enumFailure = await Record.ExceptionAsync(() => ObserveFiniteAsync(
            connection,
            transaction,
            "E",
            members.Length,
            false,
            enumActual,
            cancellationToken));

        var setFailure = await Record.ExceptionAsync(() => ObserveFiniteAsync(
            connection,
            transaction,
            "S",
            labels.Length,
            true,
            setActual,
            cancellationToken));

        // Assert
        var expectedError = database.Target.IsMariaDb
            ? 1142
            : 1064;

        Assert.Equal(
            expectedError,
            Assert.IsType<MySqlException>(enumFailure)
                .Number);

        Assert.Equal(
            expectedError,
            Assert.IsType<MySqlException>(setFailure)
                .Number);

        Assert.Empty(enumActual);
        Assert.Empty(setActual);
        Assert.Same(connection, transaction.Connection);
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    noBackslashEscapes,
                    enumActual,
                    setActual,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
