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
    public async Task InspectAsync_SelectedConstant_CheckPreservesActualColumnComparisonDomain(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var domain = await ArrangeDomainAsync(resources, target, charset, collation, sqlMode, cancellationToken);

        // Act
        var observations = await ObserveSpellingsAsync(domain, false, cancellationToken);

        // Assert
        AssertSpellings(domain, false, observations);
    }

    /// <summary>Preserves MariaDB's CHAR behavior and proves MySQL's persisted charset-loss counterexample.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public async Task InspectAsync_ByteCharacterCandidate_ExposesActualNativeSerializationBehavior(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var domain = await ArrangeDomainAsync(resources, target, charset, collation, sqlMode, cancellationToken);

        // Act
        var observations = await ObserveSpellingsAsync(domain, true, cancellationToken);

        // Assert
        AssertSpellings(domain, true, observations);

        if (!domain.MariaDb
            && charset is "latin1")
        {
            Assert.Contains(
                observations,
                observed => observed.Value == (char)0x0001 + "caf\u00e9"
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
    }

    private async Task<LiteralDomain> ArrangeDomainAsync(
        GraphTestResources resources,
        string target,
        string charset,
        string collation,
        string sqlMode,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                charset,
                collation),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        resources.Own(database);
        var context = resources.Own(database.CreateContext());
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

        var facts = policy
            .CaptureProperty(
                (IConventionEntityType)entity,
                (IConventionProperty)property)
            .Single();

        var mapping = property.GetRelationalTypeMapping();
        var helper = context.GetService<ISqlGenerationHelper>();
        var mariaDb = MySqlTestSessionFacts.IsMariaDb(context);

        var values = new[]
        {
            "\t",
            "\\x09",
            "a'" + (char)0x0001 + "\\z",
            "plain'quote",
            "caf\u00e9",
            (char)0x0001 + "café",
            (char)0x0001 + new string('é', 300),
            "\\\u00e5",
        };

        return new LiteralDomain(
            charset,
            collation,
            sqlMode,
            database,
            context,
            entity,
            property,
            policy,
            facts,
            mapping,
            helper,
            mariaDb,
            values);
    }

    /// <summary>Installs each candidate CHECK and records how the native engine treats every spelling.</summary>
    private static async Task<List<Observation>> ObserveSpellingsAsync(
        LiteralDomain domain,
        bool character,
        CancellationToken cancellationToken
    )
    {
        List<Observation> observations = [];

        for (var index = 0; index < domain.Values.Length; index++)
        {
            var expectedTable = domain.Helper.DelimitIdentifier($$"""ExpectedDomain{{index}}""");
            var checkedTable = domain.Helper.DelimitIdentifier($$"""CheckedDomain{{index}}""");
            var selectedTable = domain.Helper.DelimitIdentifier($$"""SelectedDomain{{index}}""");
            var checkName = $$"""CandidateCheck{{index}}""";
            var definition = $$"""
                 (`Id` int NOT NULL PRIMARY KEY, `Value` {{domain.Mapping.StoreType}} CHARACTER SET
                {{domain.Facts.CharacterSet!.Value}} COLLATE {{domain.Facts.Collation}} NOT NULL
                """;

            var literal = domain.Mapping.GenerateSqlLiteral(domain.Values[index]);
            var selected = domain.Policy.ComponentLiteralCheckSql(
                (IConventionEntityType)domain.Entity,
                (IConventionProperty)domain.Property,
                new GraphConstantValue(typeof(string), domain.Values[index]));

            var selectedCharacter = character && literal.StartsWith('_');
            var candidate = selectedCharacter
                ? CharacterLiteral(literal, true)
                : null;

            var candidateCheck = candidate is null
                ? selected
                : $$"""`Value` IS NOT NULL AND `Value` = {{candidate}}""";

            await MaintenanceFixture.ExecuteAsync(
                domain.Context,
                $$"""CREATE TABLE {{expectedTable}}{{definition}}) ENGINE=InnoDB""",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                domain.Context,
                $$"""
                CREATE TABLE {{checkedTable}}{{definition}}, CONSTRAINT
                {{domain.Helper.DelimitIdentifier(checkName)}} CHECK ({{candidateCheck}})) ENGINE=InnoDB
                """,
                cancellationToken);

            if (selectedCharacter)
            {
                await MaintenanceFixture.ExecuteAsync(
                    domain.Context,
                    $$"""CREATE TABLE {{selectedTable}}{{definition}}, CHECK ({{selected}})) ENGINE=InnoDB""",
                    cancellationToken);
            }

            var catalog = await GraphPrivateProofStorageTests.ReadCheckClauseAsync(
                domain.Context,
                $$"""CheckedDomain{{index}}""",
                checkName,
                false,
                cancellationToken);

            var spellings = index == domain.Values.Length - 1
                ? new[]
                {
                    domain.Values[index],
                    "\\a",
                    "\\A",
                    "\\\u00c5",
                    "\\\u00e4",
                    domain.Values[index] + "!",
                }
                : new[] { domain.Values[index], domain.Values[index] + "!" };

            for (var row = 0; row < spellings.Length; row++)
            {
                await InsertAsync(domain.Context, expectedTable, row, spellings[row], cancellationToken);
                var expected = await EqualAsync(
                    domain.Context,
                    expectedTable,
                    row,
                    domain.Values[index],
                    cancellationToken);

                var nativeCandidate = selectedCharacter && !domain.MariaDb
                    ? await EvaluateAsync(
                        domain.Context,
                        expectedTable,
                        row,
                        CharacterLiteral(literal, false),
                        cancellationToken)
                    : expected;

                var failure = await Record.ExceptionAsync(() => InsertAsync(
                    domain.Context,
                    checkedTable,
                    row,
                    spellings[row],
                    cancellationToken));

                var productFailure = selectedCharacter
                    ? await Record.ExceptionAsync(() => InsertAsync(
                        domain.Context,
                        selectedTable,
                        row,
                        spellings[row],
                        cancellationToken))
                    : failure;

                observations.Add(
                    new Observation(
                        domain.Values[index],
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

        return observations;
    }

    private static void AssertSpellings(
        LiteralDomain domain,
        bool character,
        List<Observation> observations
    )
    {
        Assert.Equal(domain.Charset, domain.Facts.CharacterSet?.Value);
        Assert.Equal(domain.Collation, domain.Facts.Collation);

        // WHY: Inspect the captured native observations in their recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < observations.Count; index++)
        {
            var observed = observations[index];
            var evidence = JsonSerializer.Serialize(
                new
                {
                    domain.Charset,
                    domain.Collation,
                    domain.SqlMode,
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
                    : observed.ProductFailure is MySqlException product && product.Number == domain.RejectedCode,
                evidence);

            Assert.True(
                observed.NativeCandidate
                    ? observed.Failure is null
                    : observed.Failure is MySqlException candidate && candidate.Number == domain.RejectedCode,
                evidence);

            if (observed.Character)
            {
                var installed = observed.Catalog.Replace(" ", string.Empty, StringComparison.Ordinal);
                var printed = CharacterLiteral(observed.Literal, domain.MariaDb)
                    .Replace(
                        " ",
                        string.Empty,
                        StringComparison.Ordinal);

                Assert.Contains(printed, installed, StringComparison.OrdinalIgnoreCase);

                if (!domain.MariaDb)
                {
                    // WHY: The actual MySQL CHECK printer drops USING; its native binary CHAR
                    // evaluation is the rejected candidate's behavior, not the selected product contract.
                    Assert.DoesNotContain("USING", installed, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        Assert.Empty(domain.Context.ChangeTracker.Entries());
        Assert.Equal(0, domain.Database.Probe.OpenReaders);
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
        var hex = literal[(separator + 1)..];

        if (separator <= 1
            || !hex.StartsWith("X'", StringComparison.Ordinal)
            || !hex.EndsWith('\''))
        {
            throw new InvalidOperationException("A charset-introduced literal must carry one hexadecimal payload.");
        }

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

    /// <summary>Holds one arranged declared column domain and the native session that inspects it.</summary>
    private sealed record LiteralDomain(
        string Charset,
        string Collation,
        string SqlMode,
        NativeDatabase Database,
        NativeContext Context,
        IEntityType Entity,
        IProperty Property,
        MySqlGraphModelPolicy Policy,
        GraphNativePropertyFacts Facts,
        RelationalTypeMapping Mapping,
        ISqlGenerationHelper Helper,
        bool MariaDb,
        string[] Values
    )
    {
        internal int RejectedCode => MariaDb
            ? 4025
            : 3819;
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
