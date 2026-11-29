namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies the selected constant CHECK and observes the native byte-CHAR counterexample.</summary>
public sealed class GraphPrivateProofLiteralDomainTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofLiteralDomainTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Retains the same actual declared charset, collation and mode matrix as the Graph regression.</summary>
    public static TheoryData<string, string, string, string> Domains => GraphPrivateProofStorageTests
        .GraphLiteralDomains;

    /// <summary>Uses native column equality as the oracle for accepted and rejected spelling classes.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public Task InspectAsync_SelectedConstant_CheckPreservesActualColumnComparisonDomain(
        string target,
        string charset,
        string collation,
        string sqlMode
    ) => InspectAsync(
        target,
        charset,
        collation,
        sqlMode,
        false,
        operationCancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Preserves MariaDB's CHAR behavior and proves MySQL's persisted charset-loss counterexample.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public Task InspectAsync_ByteCharacterCandidate_ExposesActualNativeSerializationBehavior(
        string target,
        string charset,
        string collation,
        string sqlMode
    ) => InspectAsync(
        target,
        charset,
        collation,
        sqlMode,
        true,
        operationCancellationToken: TestContext.Current.CancellationToken);

    private async Task InspectAsync(
        string target,
        string charset,
        string collation,
        string sqlMode,
        bool character,
        CancellationToken operationCancellationToken
    )
    {
        // Arrange
        var cancellationToken = operationCancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                charset,
                collation),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", [sqlMode], cancellationToken);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(DomainValue))!;

        var property = entity.FindProperty(nameof(DomainValue.Value))!;
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var facts = Assert.Single(
            policy.CaptureProperty(
                (IConventionEntityType)entity,
                (IConventionProperty)property));

        Assert.Equal(charset, facts.CharacterSet?.Value);
        Assert.Equal(collation, facts.Collation);
        var mapping = property.GetRelationalTypeMapping();
        var helper = context.GetService<ISqlGenerationHelper>();
        var mariaDb = MySqlTestSessionFacts.IsMariaDb(context);
        var rejectedCode = mariaDb
            ? 4025
            : 3819;

        var values = new[]
        {
            "\t",
            "\\x09",
            "a'\u0001\\z",
            "plain'quote",
            "caf\u00e9",
            "\u0001caf\u00e9",
            "\u0001" + new string('\u00e9', 300),
            "\\\u00e5",
        };

        var observations = new List<Observation>();

        // Act
        for (var index = 0; index < values.Length; index++)
        {
            var expectedTable = helper.DelimitIdentifier($$"""ExpectedDomain{{index}}""");
            var checkedTable = helper.DelimitIdentifier($$"""CheckedDomain{{index}}""");
            var selectedTable = helper.DelimitIdentifier($$"""SelectedDomain{{index}}""");
            var checkName = $$"""CandidateCheck{{index}}""";
            var definition = $$"""
                 (`Id` int NOT NULL PRIMARY KEY, `Value` {{mapping.StoreType}} CHARACTER SET
                {{facts.CharacterSet!.Value}} COLLATE {{facts.Collation}} NOT NULL
                """;

            var literal = mapping.GenerateSqlLiteral(values[index]);
            var selected = policy.ComponentLiteralCheckSql(
                (IConventionEntityType)entity,
                (IConventionProperty)property,
                new GraphConstantValue(typeof(string), values[index]));

            var selectedCharacter = character && literal.StartsWith('_');
            var candidate = selectedCharacter
                ? CharacterLiteral(literal, true)
                : null;

            var candidateCheck = candidate is null
                ? selected
                : $$"""`Value` IS NOT NULL AND `Value` = {{candidate}}""";

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""CREATE TABLE {{expectedTable}}{{definition}}) ENGINE=InnoDB""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                CREATE TABLE {{checkedTable}}{{definition}}, CONSTRAINT
                {{helper.DelimitIdentifier(checkName)}} CHECK ({{candidateCheck}})) ENGINE=InnoDB
                """,
                cancellationToken);

            if (selectedCharacter)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    $$"""CREATE TABLE {{selectedTable}}{{definition}}, CHECK ({{selected}})) ENGINE=InnoDB""",
                    cancellationToken);
            }

            var catalog = await GraphPrivateProofStorageTests.ReadCheckClauseAsync(
                context,
                $$"""CheckedDomain{{index}}""",
                checkName,
                false,
                cancellationToken);

            var spellings = index == values.Length - 1
                ? new[]
                {
                    values[index],
                    "\\a",
                    "\\A",
                    "\\\u00c5",
                    "\\\u00e4",
                    values[index] + "!",
                }
                : new[] { values[index], values[index] + "!" };

            for (var row = 0; row < spellings.Length; row++)
            {
                await InsertAsync(context, expectedTable, row, spellings[row], cancellationToken);
                var expected = await EqualAsync(context, expectedTable, row, values[index], cancellationToken);
                var nativeCandidate = selectedCharacter && !mariaDb
                    ? await EvaluateAsync(
                        context,
                        expectedTable,
                        row,
                        CharacterLiteral(literal, false),
                        cancellationToken)
                    : expected;

                var failure = await Record.ExceptionAsync(() => InsertAsync(
                    context,
                    checkedTable,
                    row,
                    spellings[row],
                    cancellationToken));

                var productFailure = selectedCharacter
                    ? await Record.ExceptionAsync(() => InsertAsync(
                        context,
                        selectedTable,
                        row,
                        spellings[row],
                        cancellationToken))
                    : failure;

                observations.Add(
                    new Observation(
                        values[index],
                        spellings[row],
                        literal,
                        candidateCheck,
                        catalog,
                        selectedCharacter,
                        expected,
                        nativeCandidate,
                        failure,
                        productFailure));
            }
        }

        // Assert
        // WHY: Inspect the captured native observations in their recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < observations.Count; index++)
        {
            var observed = observations[index];
            var evidence = JsonSerializer.Serialize(
                new
                {
                    charset,
                    collation,
                    sqlMode,
                    character,
                    observed.Value,
                    observed.Spelling,
                    observed.Literal,
                    observed.Candidate,
                    observed.Catalog,
                    observed.Expected,
                    observed.NativeCandidate,
                    failure = observed.Failure?.ToString(),
                    productFailure = observed.ProductFailure?.ToString(),
                });

            Assert.True(
                observed.Expected
                    ? observed.ProductFailure is null
                    : observed.ProductFailure is MySqlException product && product.Number == rejectedCode,
                evidence);

            Assert.True(
                observed.NativeCandidate
                    ? observed.Failure is null
                    : observed.Failure is MySqlException candidate && candidate.Number == rejectedCode,
                evidence);

            if (observed.Character)
            {
                var installed = observed.Catalog.Replace(" ", string.Empty, StringComparison.Ordinal);
                var printed = CharacterLiteral(observed.Literal, mariaDb)
                    .Replace(
                        " ",
                        string.Empty,
                        StringComparison.Ordinal);

                Assert.Contains(printed, installed, StringComparison.OrdinalIgnoreCase);

                if (!mariaDb)
                {
                    // WHY: The actual MySQL CHECK printer drops USING; its native binary CHAR
                    // evaluation is the rejected candidate's behavior, not the selected product contract.
                    Assert.DoesNotContain("USING", installed, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        if (character
            && !mariaDb
            && charset is "latin1")
        {
            Assert.Contains(
                observations,
                observed => observed.Value == "\u0001caf\u00e9"
                    && observed.Spelling == observed.Value
                    && observed is
                    {
                        Character: true,
                        Expected: true,
                        NativeCandidate: false,
                        Failure: MySqlException { Number: 3819 },
                        ProductFailure: null,
                    });
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static string CharacterLiteral(
        string literal,
        bool charset
    )
    {
        if (!literal.StartsWith('_'))
        {
            return literal;
        }

        var separator = literal.IndexOf(' ');
        Assert.True(separator > 1);
        var hex = literal[(separator + 1)..];
        Assert.StartsWith("X'", hex);
        Assert.EndsWith("'", hex);
        var bytes = Convert.FromHexString(hex[2..^1]);
        var arguments = bytes.Length == 0
            ? "NULL"
            : string.Join(',', bytes.Select(value => value.ToString(CultureInfo.InvariantCulture)));

        return $$"""
            CHAR({{arguments}}{{(charset
                ? string.Concat(" USING ".AsSpan(), literal.AsSpan(1, separator - 1))
                : string.Empty)}})
            """;
    }

    private static async Task<bool> EvaluateAsync(
        NativeContext context,
        string quotedTable,
        int id,
        string candidate,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(
            context,
            $$"""SELECT `Value`={{candidate}} FROM {{quotedTable}} WHERE `Id`=@id""",
            id,
            null);

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        Assert.NotNull(value);

        return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
    }

    private static async Task InsertAsync(
        NativeContext context,
        string quotedTable,
        int id,
        string value,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(
            context,
            $$"""INSERT INTO {{quotedTable}} (`Id`,`Value`) VALUES (@id,@value)""",
            id,
            value);

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> EqualAsync(
        NativeContext context,
        string quotedTable,
        int id,
        string literal,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(
            context,
            $$"""SELECT `Value`=@value FROM {{quotedTable}} WHERE `Id`=@id""",
            id,
            literal);

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        Assert.NotNull(value);

        return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
    }

    private static MySqlCommand Command(
        NativeContext context,
        string sql,
        int id,
        string? value
    )
    {
        var command = Assert
            .IsType<MySqlConnection>(context.Database.GetDbConnection())
            .CreateCommand();

        command.Transaction = (MySqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var key = command.CreateParameter();
        key.ParameterName = "@id";
        key.Value = id;
        command.Parameters.Add(key);

        if (value is not null)
        {
            var scalar = command.CreateParameter();
            scalar.ParameterName = "@value";
            scalar.Value = value;
            command.Parameters.Add(scalar);
        }

        return command;
    }

    private static void Configure(
        ModelBuilder model,
        string charset,
        string collation
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .HasCharSet(charset)
            .UseCollation(collation);

        model
            .Entity<DomainValue>()
            .ToTable("DomainTypeMappings")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainValue>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainValue>()
            .Property(row => row.Value)
            .HasMaxLength(512)
            .IsRequired();
    }

    private sealed record Observation(
        string Value,
        string Spelling,
        string Literal,
        string Candidate,
        string Catalog,
        bool Character,
        bool Expected,
        bool NativeCandidate,
        Exception? Failure,
        Exception? ProductFailure
    );

    /// <summary>Supplies the actual native mapping and declared column comparison domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainValue
    {
        /// <summary>Gets or sets the physical fixture key.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual selected text value.</summary>
        public string Value { get; set; } = string.Empty;
    }
}
