namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeTemporaryDomainAlternativeTests
{
    /// <summary>Checks MariaDB cursor inheritance and MySQL's rejected grammar plus native CTAS reference.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task ObserveCursorFiniteAsync_CursorRowTypeof_PreservesFiniteOrderAndSetBit63WithoutSourceGrants(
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
        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "Finite",
            "E",
            members.Length,
            false,
            enumActual,
            database.Target.IsMariaDb,
            cancellationToken);

        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "Finite",
            "S",
            labels.Length,
            true,
            setActual,
            database.Target.IsMariaDb,
            cancellationToken);

        // Assert
        Assert.Equal(members, enumActual);
        Assert.Equal(labels, setActual);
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks the pinned hex member grammar against original Unicode and control bytes.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task ObserveCursorFiniteAsync_HexMembers_PreserveControlQuoteBackslashAndUnicodeInBothSqlModes(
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
            "nul\0inside",
            "line\nfeed",
            "carriage\rreturn",
            "sub" + (char)0x001A + "inside",
            "q'uote",
            "back\\slash",
            "\U0001F642",
        };

        var declaration = string.Join(",", members.Select(HexLiteral));
        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE `HexFinite` (`E` ENUM({{declaration}}) CHARACTER SET utf8mb4 COLLATE
            utf8mb4_bin NULL,`S` SET({{declaration}}) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL)
            ENGINE=InnoDB
            """,
            cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        List<string> enumActual = [];
        List<string> setActual = [];
        List<string> catalog = [];

        // Act
        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "HexFinite",
            "E",
            members.Length,
            false,
            enumActual,
            database.Target.IsMariaDb,
            cancellationToken);

        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "HexFinite",
            "S",
            members.Length,
            true,
            setActual,
            database.Target.IsMariaDb,
            cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SHOW FULL COLUMNS FROM `HexFinite`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            while (await native.ReadAsync(cancellationToken))
            {
                catalog.Add(native.GetString(1));
                _output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            target,
                            field = native.GetString(0),
                            extra = MySqlTestSessionFacts.DescribeCell(native, 6),
                        }));

                Assert.Equal("utf8mb4_bin", native.GetString(2));
                Assert.True(native.IsDBNull(5));
                Assert.Equal(string.Empty, native.GetString(6));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        // Assert
        Assert.Equal(members, enumActual);
        Assert.Equal(members, setActual);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 2
                : 0,
            catalog.Count);

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    noBackslashEscapes,
                    enumActual,
                    setActual,
                    catalog,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
