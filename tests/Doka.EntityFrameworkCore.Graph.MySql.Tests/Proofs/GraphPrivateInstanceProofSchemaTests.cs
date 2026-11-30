using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises generated proof-address DDL, independently of mutation permits or proof freshness.</summary>
public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    private const int CompleteKeyLabelLength = 767;
    private static readonly string[] s_expectedStringU0001F600Z = ["\U0001F600", "z"];
    private static readonly string[] s_expectedStringZu0001F600 = ["z", "\U0001F600"];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphPrivateInstanceProofSchemaTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Retains distinct declared source and normalized private-family representations.</summary>
    public static TheoryData<string, string> ActualColumnCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var changes = new[]
            {
                "none",
                "source-label",
                "source-case",
                "private-width",
                "private-collation",
                "valid-quote",
                "valid-space",
                "valid-attributes",
                "valid-doubledquote",
                "valid-trailing",
                "valid-set-order",
                "source-set-order",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var changeValue in changes)
                {
                    result.Add(targetValue.Alias, changeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates actual DDL escaping from a later change of the current native SQL mode.</summary>
    public static TheoryData<string, bool> CatalogModeCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Separates member spelling from ordinal drift under both actual DDL escaping modes.</summary>
    public static TheoryData<string, bool, string> FiniteSourceDriftCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool, string>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false, "case");
                result.Add(targetValue.Alias, true, "case");
                result.Add(targetValue.Alias, false, "order");
                result.Add(targetValue.Alias, true, "order");
            }

            return result;
        }
    }

    public static TheoryData<string, string, byte, byte, int> DomainCases
    {
        get
        {
            var cases = new TheoryData<string, string, byte, byte, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "branches", 0, 0, 0);
                cases.Add(target.Alias, "branches", 1, 0, 0);
                cases.Add(
                    target.Alias,
                    "branches",
                    2,
                    0,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(target.Alias, "correlated", 0, 1, 0);
                cases.Add(target.Alias, "correlated", 1, 0, 0);
                cases.Add(
                    target.Alias,
                    "correlated",
                    0,
                    0,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(
                    target.Alias,
                    "correlated",
                    1,
                    1,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(target.Alias, "allmapped", 2, 2, 0);
                cases.Add(target.Alias, "mixed", 0, 2, 0);
                cases.Add(target.Alias, "mixed", 2, 0, 0);
                cases.Add(
                    target.Alias,
                    "mixed",
                    1,
                    1,
                    target.IsMariaDb
                        ? 4025
                        : 3819);
            }

            return cases;
        }
    }

    public static TheoryData<string, byte, long, int> LocalCases
    {
        get
        {
            var cases = new TheoryData<string, byte, long, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 0, 7, 0);
                cases.Add(
                    target.Alias,
                    1,
                    7,
                    target.IsMariaDb
                        ? 4025
                        : 3819);

                cases.Add(target.Alias, 0, 999, 1452);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> RepresentationCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var representation in new[]
                    {
                        "varchar",
                        "char",
                        "binary",
                        "fixedbinary",
                        "decimal",
                        "unsigned",
                        "mixedsign",
                        "bit",
                        "time",
                    })
                {
                    cases.Add(target.Alias, representation);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> CharacterCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> GuidCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var storeType in new[] { "char(36)", "varchar(36)", "binary(16)", "uuid" })
                {
                    cases.Add(target.Alias, storeType);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> WorksetCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Combines selected engines with both prepared and unprepared GUID round-trip paths.</summary>
    public static TheoryData<string, bool> GuidWireCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, string, string, string, string, string, string> FiniteDomainCases
    {
        get
        {
            var cases = new TheoryData<string, string, string, string, string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(
                    target.Alias,
                    "enum-overlap",
                    "enum('a','b')",
                    "enum('b','c')",
                    "enum('a','b','c')",
                    "b",
                    "b");

                cases.Add(
                    target.Alias,
                    "enum-reordered",
                    "enum('a','b')",
                    "enum('b','a')",
                    "enum('a','b')",
                    "a",
                    "a");

                cases.Add(
                    target.Alias,
                    "enum-alias",
                    "enum('a','b')",
                    "enum('A','c')",
                    "enum('a','b','c')",
                    "a",
                    "A");

                cases.Add(
                    target.Alias,
                    "set-overlap",
                    "set('a','b')",
                    "set('b','c')",
                    "set('a','b','c')",
                    "a,b",
                    "b,c");

                cases.Add(
                    target.Alias,
                    "set-reordered",
                    "set('a','b')",
                    "set('b','a')",
                    "set('a','b')",
                    "a,b",
                    "a,b");

                cases.Add(
                    target.Alias,
                    "set-reordered-single",
                    "set('a','b')",
                    "set('b','a')",
                    "set('a','b')",
                    "a",
                    "a");
            }

            return cases;
        }
    }

    /// <summary>Pairs MySQL targets with an ENUM label at the complete-key boundary, beyond MySQL's label limit.</summary>
    public static TheoryData<string, bool> OversizedFiniteLabelCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];

                if (!target.IsMariaDb)
                {
                    cases.Add(target.Alias, false);
                    cases.Add(target.Alias, true);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, string, string, string, string, string, int> FiniteModeCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string, string, string, string, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var noEscapes in new[] { false, true })
                {
                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "case-only",
                        "enum('a')",
                        "enum('A')",
                        "a",
                        "A",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "doubled-quote",
                        "enum('O''Brien')",
                        "enum('D''Angelo')",
                        "O'Brien",
                        "D'Angelo",
                        8);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "backslash",
                        "enum('x\\\\y')",
                        "enum('z')",
                        noEscapes
                            ? "x\\\\y"
                            : "x\\y",
                        "z",
                        4);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "percent",
                        "enum('x\\%')",
                        "enum('z')",
                        "x\\%",
                        "z",
                        3);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "underscore",
                        "enum('x\\_')",
                        "enum('z')",
                        "x\\_",
                        "z",
                        3);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "unicode",
                        "enum('\u00E9')",
                        "enum('\U0001F600')",
                        "\u00E9",
                        "\U0001F600",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "trailing-space",
                        "enum('a   ')",
                        "enum('bb ')",
                        "a",
                        "bb",
                        2);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "empty-set",
                        "set('a')",
                        "set('b')",
                        "",
                        "b",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "comma-enum",
                        "enum('a,b')",
                        "enum('c')",
                        "a,b",
                        "c",
                        3);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "double-quote",
                        "enum(\"a\")",
                        "enum(\"b\")",
                        "a",
                        "b",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "inline-bin",
                        "enum('a') COLLATE utf8mb4_bin",
                        "enum('A') COLLATE utf8mb4_bin",
                        "a",
                        "A",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "inline-charset",
                        "enum('a') CHARACTER SET latin1 COLLATE latin1_bin",
                        "enum('A') CHARACTER SET latin1 COLLATE latin1_bin",
                        "a",
                        "A",
                        1);

                    if (target.IsMariaDb)
                    {
                        var wide = new string('a', CompleteKeyLabelLength);
                        cases.Add(
                            target.Alias,
                            noEscapes,
                            "complete-key-boundary",
                            $$"""enum('{{wide}}')""",
                            "enum('b')",
                            wide,
                            "b",
                            CompleteKeyLabelLength);
                    }
                    else
                    {
                        // WHY: MySQL limits each ENUM label to 255 characters. The wider MariaDB boundary is a
                        // native negative there, and the actual MySQL maximum is exercised too.
                        var nativeMaximum = new string('a', 255);
                        cases.Add(
                            target.Alias,
                            noEscapes,
                            "native-enum-boundary",
                            $$"""enum('{{nativeMaximum}}')""",
                            "enum('b')",
                            nativeMaximum,
                            "b",
                            255);
                    }
                }

                cases.Add(
                    target.Alias,
                    false,
                    "escaped-quote",
                    "enum('O\\'Brien')",
                    "enum('x')",
                    "O'Brien",
                    "x",
                    7);
            }

            return cases;
        }
    }

    /// <summary>Checks each own declaration rather than demanding ENUM sources equal their VARCHAR family.</summary>
    [Theory]
    [MemberData(nameof(ActualColumnCases))]
    public async Task ReadAsync_ActualSourceAndPrivateFamilyColumns_MatchTheirOwnCompleteDeclarations(
        string target,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var firstType = change switch
        {
            "valid-quote" => "enum(\"a\",\"bb\")",
            "valid-space" => "ENUM('a', 'bb')",
            "valid-attributes" => "enum('a','bb') COLLATE utf8mb4_unicode_ci",
            "valid-doubledquote" => "enum('O''Brien','bb')",
            "valid-trailing" => "enum('a   ','bb ')",
            "valid-set-order" or "source-set-order" => "set('a','b')",
            _ => "enum('a','bb')",
        };

        var secondType = change is "valid-set-order" or "source-set-order"
            ? "set('b','a')"
            : "enum('A','ccc')";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, firstType, secondType, firstType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var ddl = change switch
        {
            "none"
                or "valid-quote"
                or "valid-space"
                or "valid-attributes"
                or "valid-doubledquote"
                or "valid-trailing"
                or "valid-set-order" => null,
            "source-label" => "ALTER TABLE `RangeA` MODIFY `Id` ENUM('a','cc') NOT NULL",
            "source-case" => "ALTER TABLE `RangeA` MODIFY `Id` ENUM('a','BB') NOT NULL",
            "source-set-order" => "ALTER TABLE `RangeA` MODIFY `Id` SET('b','a') NOT NULL",
            "private-width" => "ALTER TABLE `RangeProofs` MODIFY `GraphAddress1` VARCHAR(4) NOT NULL",
            "private-collation" => """
                ALTER TABLE `RangeProofs` MODIFY `GraphAddress1` VARCHAR(3) CHARACTER
                SET utf8mb4 COLLATE utf8mb4_bin NOT NULL
                """,
            _ => throw new ArgumentException("Unknown actual column qualification case.", nameof(change)),
        };

        if (ddl is not null)
        {
            await context.Database.ExecuteSqlRawAsync(ddl, cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(RangeGraph<string>));
        var descriptor = binding.Descriptor;
        var privateOwner = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var properties = new[]
        {
            context
                .Model
                .FindEntityType(typeof(RangeA<string>))
                ?.FindProperty(nameof(RangeA<>.Id))
            ?? throw new InvalidOperationException("The actual first source identity is absent."),
            context
                .Model
                .FindEntityType(typeof(RangeB<string>))
                ?.FindProperty(nameof(RangeB<>.Id))
            ?? throw new InvalidOperationException("The actual second source identity is absent."),
            privateOwner.FindProperty("GraphAddress1")
            ?? throw new InvalidOperationException("The actual selected family address is absent."),
        };

        var expected = properties
            .Select(property => descriptor.NativeFacts!.Properties.Single(fact =>
                fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name))
            .ToArray();

        var addresses = expected
            .Select(fact => new MySqlGraphNativeColumnFacts.Address(
                fact.Schema,
                fact.TableName ?? throw new InvalidOperationException("The actual source table is absent."),
                fact.ColumnName ?? throw new InvalidOperationException("The actual source column is absent.")))
            .ToArray();

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        // Act
        var actual = await MySqlGraphNativeColumnFacts.ReadAsync(scope.Lease, execution, addresses, cancellationToken);
        var matches = new bool[actual.Length];

        for (var index = 0; index < matches.Length; index++)
        {
            matches[index] = MySqlGraphNativeColumnFacts.MatchesDeclaredColumn(
                actual[index],
                properties[index],
                expected[index]);
        }

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                change is not ("source-label" or "source-case" or "source-set-order"),
                true,
                change is not ("private-width" or "private-collation"),
            },
            matches);

        Assert.Equal(
            change is "valid-set-order" or "source-set-order"
                ? "set"
                : "enum",
            actual[0].DataType);

        Assert.Equal(
            change is "valid-set-order" or "source-set-order"
                ? "set"
                : "enum",
            actual[1].DataType);

        Assert.Equal("varchar", actual[2].DataType);
        Assert.NotEqual(actual[0].ColumnType, actual[2].ColumnType);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Records catalog spelling and preserves prepared native values with their row oracle.</summary>
    [Theory]
    [MemberData(nameof(CatalogModeCases))]
    public async Task InsertRangeAsync_FiniteCatalogRendering_ObservesDdlAndCurrentModesWithoutGuessingADecoder(
        string target,
        bool ddlNoEscapes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        await using var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<string>(
                model,
                "enum('x\\\\y','O''Brien','\U0001F600')",
                "enum('z')",
                "enum('x\\\\y','O''Brien','\U0001F600')"),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = ddlNoEscapes,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(transport.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var mode = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        mode.CommandText = "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')";
        await mode.ExecuteNonQueryAsync(cancellationToken);
        mode.CommandText = ddlNoEscapes
            ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
            : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

        await mode.ExecuteNonQueryAsync(cancellationToken);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        const string? left = "\U0001F600";
        var binding = GraphBinding.Create(context, typeof(RangeGraph<string>));
        var metadata = context.Model.FindEntityType(typeof(RangeA<string>))
            ?? throw new InvalidOperationException("The actual finite source is absent.");

        var store = StoreObjectIdentifier.Table(
            metadata.GetTableName()
            ?? throw new InvalidOperationException("The actual finite source table is absent."),
            metadata.GetSchema());

        var property = metadata.FindProperty(nameof(RangeA<>.Id))
            ?? throw new InvalidOperationException("The actual finite source identity is absent.");

        var addresses = new[]
        {
            new MySqlGraphNativeColumnFacts.Address(
                store.Schema,
                store.Name,
                property.GetColumnName(store) ?? throw new InvalidOperationException("The physical column is absent.")),
        };

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();

        // Act
        await InsertRangeAsync(context, 0, left, operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, "z", operationCancellationToken: cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var before = await MySqlGraphNativeColumnFacts.ReadAsync(scope.Lease, execution, addresses, cancellationToken);
        mode.Transaction = host.GetDbTransaction();
        mode.CommandText = ddlNoEscapes
            ? "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')"
            : "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')";

        await mode.ExecuteNonQueryAsync(cancellationToken);
        var after = await MySqlGraphNativeColumnFacts.ReadAsync(scope.Lease, execution, addresses, cancellationToken);
        mode.CommandText = "SELECT @@SESSION.sql_mode";
        var currentMode = await mode.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native session did not return its current SQL mode.");

        var observed = await ObserveFiniteProofAsync(context, cancellationToken);
        await scope.CompleteAsync(cancellationToken);
        _output.WriteLine(
            "DDL NoBackslashEscapes={0}; current={1}; COLUMN_TYPE before=[{2}]; after=[{3}]",
            ddlNoEscapes,
            currentMode,
            before[0].ColumnType,
            after[0].ColumnType);

        _output.WriteLine(
            "COLUMN_TYPE UTF8 before={0}; after={1}",
            Convert.ToHexString(Encoding.UTF8.GetBytes(before[0].ColumnType)),
            Convert.ToHexString(Encoding.UTF8.GetBytes(after[0].ColumnType)));

        // Assert
        Assert.Equal(
            !ddlNoEscapes,
            currentMode
                .Split(',')
                .Contains("NO_BACKSLASH_ESCAPES", StringComparer.OrdinalIgnoreCase));

        Assert.Equal(left, observed.FirstSource);
        Assert.Equal("z", observed.SecondSource);
        Assert.Equal(new[] { left, "z" }, observed.Values);
        Assert.Equal(observed.SourceEquality, observed.StoredEquality);
        Assert.Equal("enum", before[0].DataType);
        Assert.Equal("enum", after[0].DataType);
        Assert.Equal("utf8mb4", before[0].CharacterSet);
        Assert.Equal("utf8mb4", after[0].CharacterSet);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Admits actual UTF8MB4 finite values through the real installed-workset column gate.</summary>
    [Theory]
    [MemberData(nameof(CatalogModeCases))]
    public async Task
        ValidateInstalledSchemaAsync_NonBmpFiniteSourcesAndTheirVarcharFamily_PassActualOwnColumnAdmission(
            string target,
            bool ddlNoEscapes
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        const string first = "enum('\U0001F600','z')";

        // WHY: These declarations have the same complete member domain. Different spelling
        // selects the already supported VARCHAR family without adding a second equality difference.
        const string second = "ENUM('\U0001F600', 'z')";
        await using var context = new NativeContext(options.Options)
        {
            Configuration = model =>
            {
                ConfigureRange<string>(model, first, second, first);
                model.HasGraph<RangeGraph<string>>(graph => graph.UseInstalledWorksets("UnicodeWork"));
            },
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = ddlNoEscapes,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(transport.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var mode = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        mode.CommandText = "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')";
        await mode.ExecuteNonQueryAsync(cancellationToken);
        mode.CommandText = ddlNoEscapes
            ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
            : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

        await mode.ExecuteNonQueryAsync(cancellationToken);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await InsertRangeAsync(context, 0, "\U0001F600", operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, "z", operationCancellationToken: cancellationToken);
        var binding = GraphBinding.Create(context, typeof(RangeGraph<string>));
        var privateOwner = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var privateType = privateOwner
            .FindProperty("GraphAddress1")
            ?.GetColumnType();

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        mode.Transaction = host.GetDbTransaction();
        mode.CommandText = "SELECT @@SESSION.sql_mode";
        var actualMode = await mode.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native session did not return its actual SQL mode.");

        var stored = await ObserveFiniteProofAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphWorksetModelPolicy.ValidateInstalledSchemaAsync(session, cancellationToken));

        // WHY: The Act phase deliberately closes session before Assert.Equal( and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.Equal(
            ddlNoEscapes,
            actualMode
                .Split(',')
                .Contains("NO_BACKSLASH_ESCAPES", StringComparer.OrdinalIgnoreCase));

        Assert.Equal("\U0001F600", stored.FirstSource);
        Assert.Equal("z", stored.SecondSource);
        Assert.Equal(s_expectedStringU0001F600Z, stored.Values);
        Assert.Equal(stored.SourceEquality, stored.StoredEquality);
        Assert.Equal("varchar(1)", privateType);
        Assert.Null(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects source-member drift hidden by the existing catalog comparison.</summary>
    [Theory]
    [MemberData(nameof(FiniteSourceDriftCases))]
    public async Task ValidateInstalledSchemaAsync_InstalledWorksets_RejectActualFiniteSourceMemberOrOrderDrift(
        string target,
        bool ddlNoEscapes,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        var order = change is "order";
        var first = order
            ? "enum('\U0001F600','\U0001F601','z')"
            : "enum('\U0001F600','z')";

        var second = order
            ? "ENUM('\U0001F600', '\U0001F601', 'z')"
            : "ENUM('\U0001F600', 'z')";

        var actualType = order
            ? "enum('\U0001F601','\U0001F600','z')"
            : "enum('\U0001F600','Z')";

        // WHY: Binary equality makes both supplementary members distinct native keys. The
        // ordinary unicode_ci profile remains the explicit positive and member-case control.
        var collation = order
            ? "utf8mb4_bin"
            : "utf8mb4_unicode_ci";

        var declaredMembers = order
            ? new[] { "\U0001F600", "\U0001F601", "z" }
            : ["\U0001F600", "z"];

        var actualMembers = order
            ? new[] { "\U0001F601", "\U0001F600", "z" }
            : ["\U0001F600", "Z"];

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model =>
            {
                ConfigureRange<string>(model, first, second, first, collation);
                model.HasGraph<RangeGraph<string>>(graph => graph.UseInstalledWorksets("UnicodeWork"));
            },
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = ddlNoEscapes,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(transport.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')";
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = ddlNoEscapes
            ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
            : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

        await command.ExecuteNonQueryAsync(cancellationToken);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await InsertRangeAsync(context, 0, "z", operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, "\U0001F600", operationCancellationToken: cancellationToken);
        command.CommandText = $$"""
            ALTER TABLE `RangeA` MODIFY `Id` {{actualType}} CHARACTER SET utf8mb4 COLLATE {{collation}} NOT NULL
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "INSERT INTO `RangeA` (`Id`) VALUES (@ordinal)";
        var ordinal = command.CreateParameter();
        ordinal.ParameterName = "@ordinal";
        ordinal.DbType = DbType.UInt64;
        command.Parameters.Add(ordinal);
        await PrepareFixtureCommandAsync(command, operationCancellationToken: cancellationToken);

        for (var index = 1; index < actualMembers.Length; index++)
        {
            // WHY: Numeric ENUM assignment reads the real installed ordinal domain. It does
            // not reuse the model grammar, the catalog string, or current-row membership as proof.
            ordinal.Value = (ulong)index;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        command.Parameters.Clear();
        command.CommandText = "SELECT `Id` FROM `RangeA` ORDER BY `Id` + 0";
        await PrepareFixtureCommandAsync(command, operationCancellationToken: cancellationToken);
        List<string> members = [];

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                members.Add(reader.GetString(0));
            }
        }

        command.CommandText = "DELETE FROM `RangeA` WHERE `Id` + 0 < @last";
        var last = command.CreateParameter();
        last.ParameterName = "@last";
        last.DbType = DbType.UInt64;
        last.Value = (ulong)actualMembers.Length;
        command.Parameters.Add(last);
        await PrepareFixtureCommandAsync(command, operationCancellationToken: cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.Parameters.Clear();
        var binding = GraphBinding.Create(context, typeof(RangeGraph<string>));
        var source = context.Model.FindEntityType(typeof(RangeA<string>))
            ?? throw new InvalidOperationException("The finite source is absent.");

        var installed = context.Model.FindEntityType(binding.Descriptor.Workset.OwnerEntityName)
            ?? throw new InvalidOperationException("The installed operation owner is absent.");

        var sourceProperty = source.FindProperty(nameof(RangeA<>.Id))
            ?? throw new InvalidOperationException("The actual finite source identity is absent.");

        var installedProperty = installed.FindProperty("G1")
            ?? throw new InvalidOperationException("The installed finite scope identity is absent.");

        var addresses = new[] { ColumnAddress(sourceProperty), ColumnAddress(installedProperty) };
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        command.Transaction = host.GetDbTransaction();
        command.CommandText = "SELECT @@SESSION.sql_mode";
        var actualMode = await command.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native session did not return its actual SQL mode.");

        var stored = await ObserveFiniteProofAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var columns = await MySqlGraphNativeColumnFacts.ReadAsync(session, addresses, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlGraphWorksetModelPolicy.ValidateInstalledSchemaAsync(session, cancellationToken));

        // WHY: The Act phase deliberately closes session before Assert.Equal( and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.Equal(
            ddlNoEscapes,
            actualMode
                .Split(',')
                .Contains("NO_BACKSLASH_ESCAPES", StringComparer.OrdinalIgnoreCase));

        Assert.Equal(actualMembers, members);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Assert.NotEqual(declaredMembers, members.ToArray());
        Assert.Equal(
            order
                ? "z"
                : "Z",
            stored.FirstSource);

        Assert.Equal("\U0001F600", stored.SecondSource);
        Assert.Equal(s_expectedStringZu0001F600, stored.Values);
        Assert.Equal(stored.SourceEquality, stored.StoredEquality);
        Assert.Equal(first, sourceProperty.GetColumnType());
        Assert.Equal("enum", columns[0].DataType);
        Assert.Equal("utf8mb4", columns[0].CharacterSet);
        Assert.Equal(collation, columns[0].Collation);
        Assert.True(StringComparer.OrdinalIgnoreCase.Equals(columns[0].ColumnType, columns[1].ColumnType));
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static MySqlGraphNativeColumnFacts.Address ColumnAddress(
        IProperty property
    )
    {
        var entity = property.DeclaringType as IEntityType
            ?? throw new InvalidOperationException("The finite field has no actual entity owner.");

        var table = StoreObjectIdentifier.Table(
            entity.GetTableName()
            ?? throw new InvalidOperationException("The finite field has no actual table."),
            entity.GetSchema());

        return new MySqlGraphNativeColumnFacts.Address(
            table.Schema,
            table.Name,
            property.GetColumnName(table)
            ?? throw new InvalidOperationException("The finite field has no actual physical column."));
    }

    /// <summary>Requires exact binary GUID round trips for both native wire protocols with aligned escape
    /// settings.</summary>
    /// <param name="target">The selected native engine with its isolated probe database.</param>
    /// <param name="prepared">Whether the command uses the supported prepared binary protocol.</param>
    [Theory]
    [MemberData(nameof(GuidWireCases))]
    public async Task ExecuteNonQueryAsync_AlignedNoBackslashEscapesGuidParameters_PreserveBytes(
        string target,
        bool prepared
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var settings = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = true,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(settings.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')";
        await query.ExecuteNonQueryAsync(cancellationToken);
        query.CommandText = "CREATE TABLE `GuidWireProbe` (`Id` int NOT NULL PRIMARY KEY, `Token` binary(16) NOT NULL)";
        await query.ExecuteNonQueryAsync(cancellationToken);
        query.CommandText = "SELECT @@SESSION.sql_mode";
        var mode = await query.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native probe did not return its actual session mode.");

        var actualSettings = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString);

        // Act
        await using var insert = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        insert.CommandText = "INSERT INTO `GuidWireProbe` (`Id`, `Token`) VALUES (1, @value)";
        var value = insert.CreateParameter();
        value.ParameterName = "@value";
        value.Value = Guid.Empty;
        value.DbType = DbType.Guid;
        insert.Parameters.Add(value);

        if (prepared)
        {
            await PrepareFixtureCommandAsync(insert, operationCancellationToken: cancellationToken);
        }

        var actualPrepared = insert is MySqlCommand { IsPrepared: true };
        var failure = await Record.ExceptionAsync(async () => await insert.ExecuteNonQueryAsync(cancellationToken));
        query.CommandText = "SELECT COUNT(*) FROM `GuidWireProbe`";
        var rawRows = await query.ExecuteScalarAsync(cancellationToken);
        var rows = rawRows switch
        {
            long count => count,
            ulong count and <= long.MaxValue => (long)count,
            _ => throw new InvalidOperationException("The native probe did not return its actual row count."),
        };

        query.CommandText = "SELECT HEX(`Token`) FROM `GuidWireProbe` WHERE `Id` = 1";
        var bytes = await query.ExecuteScalarAsync(cancellationToken);
        var failureText = failure switch
        {
            MySqlException native => native.Number.ToString(CultureInfo.InvariantCulture) + ": " + native.Message,
            null => "none",
            _ => failure.GetType()
                    .Name
                + ": "
                + failure.Message,
        };

        _output.WriteLine(
            "Prepared={0}; DriverNoBackslashEscapes={1}; GuidFormat={2}; Rows={3}; Hex={4}; Failure={5}",
            actualPrepared,
            actualSettings.NoBackslashEscapes,
            actualSettings.GuidFormat,
            rows,
            bytes ?? "(null)",
            failureText);

        // Assert
        Assert.True(actualSettings.NoBackslashEscapes);
        Assert.Contains("NO_BACKSLASH_ESCAPES", mode.Split(','), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(MySqlGuidFormat.Binary16, actualSettings.GuidFormat);
        Assert.Equal(prepared, actualPrepared);

        Assert.Null(failure);
        Assert.Equal(1, rows);
        Assert.Equal(new string('0', 32), bytes);
    }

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

    private static async Task<NativeContext> OpenFiniteContextAsync(
        NativeDatabase database,
        bool noEscapes,
        string first,
        string second,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<string>(model, first, second, first),
            EngineVersion = database.Target.ServerVersion,
        };

        try
        {
            database.TrackContext(context);
            var transport = new MySqlConnectionStringBuilder(
                context.Database.GetDbConnection()
                    .ConnectionString)
            {
                NoBackslashEscapes = noEscapes,
                IgnorePrepare = false,
            };

            // WHY: The connector's text lexer uses its connection option, not a later SET command.
            // Keep that option aligned while deliberately exercising both actual native SQL modes.
            context.Database.SetConnectionString(transport.ConnectionString);
            await context.Database.OpenConnectionAsync(cancellationToken);
            await using var mode = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            mode.CommandText = "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')";
            await mode.ExecuteNonQueryAsync(cancellationToken);
            mode.CommandText = noEscapes
                ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
                : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

            await mode.ExecuteNonQueryAsync(cancellationToken);

            return context;
        }
        catch
        {
            await context.DisposeAsync();

            throw;
        }
    }

    [Theory]
    [MemberData(nameof(FiniteDomainCases))]
    public async Task
        ExecuteSqlInterpolatedAsync_ClosedNative_UnionCandidateExposesCaseAndSetOrderLossAgainstOrdinarySources(
            string target,
            string profile,
            string first,
            string second,
            string candidate,
            string left,
            string right
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, first, second, candidate, globalProof: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Act
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `RangeA` (`Id`) VALUES ({left})",
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `RangeB` (`Id`) VALUES ({right})",
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO `RangeNodes` (`Id`, `Kind`, `GraphId`) SELECT {1L}, {0}, `Id` FROM `RangeA`
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO `RangeNodes` (`Id`, `Kind`, `GraphId`) SELECT {2L}, {1}, `Id` FROM `RangeB`
            """,
            cancellationToken);

        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var firstSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var secondSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `GraphId` FROM `RangeNodes` ORDER BY `Id`";
        await using var candidateReader = await query.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await candidateReader.ReadAsync(cancellationToken))
        {
            values.Add(candidateReader.GetString(0));
        }

        // WHY: Close candidateReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await candidateReader.DisposeAsync();
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphId` = b.`GraphId` FROM `RangeNodes` a CROSS JOIN `RangeNodes` b
        WHERE a.`Id` = 1 AND b.`Id` = 2)
        """;

        await using var comparison = await query.ExecuteReaderAsync(cancellationToken);
        await comparison.ReadAsync(cancellationToken);
        var sourceEquality = comparison.GetBoolean(0);
        var candidateEquality = comparison.GetBoolean(1);
        _output.WriteLine(
            "Profile={0}; Sources=[{1}],[{2}]; Candidate=[{3}]; Equality={4}/{5}",
            profile,
            firstSource ?? "(null)",
            secondSource ?? "(null)",
            string.Join("]/[", values),
            sourceEquality,
            candidateEquality);

        // Assert
        Assert.Equal(2, values.Count);
        Assert.Equal(profile is not "set-reordered", sourceEquality == candidateEquality);
        var fullValuesPreserved = StringComparer.Ordinal.Equals(firstSource as string, values[0])
            && StringComparer.Ordinal.Equals(secondSource as string, values[1]);

        Assert.Equal(profile is not ("enum-alias" or "set-reordered"), fullValuesPreserved);
        Assert.DoesNotContain(context.Model.GetEntityTypes(), entity => entity.GetTableName() == "RangeProofs");
    }

    [Theory]
    [MemberData(nameof(FiniteDomainCases))]
    public async Task InsertRangeAsync_ActualProductionVarchar_PreservesFiniteSourceValuesAndNativeEquality(
        string target,
        string profile,
        string first,
        string second,
        string canonical,
        string left,
        string right
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, first, second, canonical),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Act
        await InsertRangeAsync(context, 0, left, operationCancellationToken: cancellationToken);
        await InsertRangeAsync(context, 1, right, operationCancellationToken: cancellationToken);
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var firstSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var secondSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs` ORDER BY `GraphAddress0`";
        await using var valuesReader = await query.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await valuesReader.ReadAsync(cancellationToken))
        {
            values.Add(valuesReader.GetString(0));
        }

        // WHY: Close valuesReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await valuesReader.DisposeAsync();
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1)
        """;

        await using var comparison = await query.ExecuteReaderAsync(cancellationToken);
        await comparison.ReadAsync(cancellationToken);
        var sourceEquality = comparison.GetBoolean(0);
        var storedEquality = comparison.GetBoolean(1);

        // WHY: Close comparison before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await comparison.DisposeAsync();
        query.CommandText = """
        SELECT DATA_TYPE FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'RangeProofs' AND COLUMN_NAME = 'GraphAddress1'
        """;

        var physicalType = await query.ExecuteScalarAsync(cancellationToken);

        // Assert
        Assert.Equal(2, values.Count);
        Assert.Equal(firstSource, values[0]);
        Assert.Equal(secondSource, values[1]);
        Assert.Equal(sourceEquality, storedEquality);
        Assert.Equal("varchar", physicalType);
        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        Assert.Equal(
            profile.StartsWith("set", StringComparison.Ordinal)
                ? "varchar(3)"
                : "varchar(1)",
            proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(DomainCases))]
    public async Task ExecuteSqlInterpolatedAsync_GlobalDdl_PreservesCompleteInstanceBranchesAndRejectsInvalidTuples(
        string target,
        string variant,
        byte kind,
        byte flavor,
        int expectedError
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureDomain(model, variant),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `FamilyProofs` (`GraphAddress0`, `GraphAddress1`, `GraphAddress2`, `PrivateVersion`)
                VALUES ({kind}, {flavor}, {7L}, {Guid.Empty})
                """,
                TestContext.Current.CancellationToken));

        var count = await context
            .Database
            .SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM `FamilyProofs`")
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        AssertError(failure, expectedError);
        Assert.Equal(
            expectedError == 0
                ? 1
                : 0,
            count);

        Assert.Contains(
            database.SchemaCommands,
            command => command.Sql.Contains(
                "CREATE TABLE `FamilyProofs`",
                StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(LocalCases))]
    public async Task ExecuteSqlInterpolatedAsync_SourceLocalProof_PreservesItsOwnLiteralAndPhysicalForeignKey(
        string target,
        byte kind,
        long owner,
        int expectedError
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureDomain(model, "branches"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `FamilyA` (`Id`, `Flavor`) VALUES ({7L}, {0})",
            TestContext.Current.CancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `LocalAProofs` (`GraphAddress0`, `GraphAddress1`, `GraphAddress2`, `PrivateVersion`)
                VALUES ({kind}, {0}, {owner}, {Guid.Empty})
                """,
                TestContext.Current.CancellationToken));

        var count = await context
            .Database
            .SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM `LocalAProofs`")
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        AssertError(failure, expectedError);
        Assert.Equal(
            expectedError == 0
                ? 1
                : 0,
            count);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteSqlInterpolatedAsync_FixedInstanceProofs_RetainTheOriginalScalarMapping(
        string target
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                model
                    .Entity<FixedNode>()
                    .ToTable("FixedNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model.HasGraph<FixedGraph>(graph =>
                {
                    graph
                        .IsDirected()
                        .FixedInstance(7L);

                    graph.Nodes<FixedNode>(source => source.HasNodeKey(row => row.Id));
                    graph.PrivateInstanceProofs(proof => proof
                        .Version()
                        .ToTable("FixedProofs"));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();

        // Act
        var changed = await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO `FixedProofs` (`GraphAddress0`, `PrivateVersion`) VALUES ({7L}, {Guid.Empty})
            """,
            TestContext.Current.CancellationToken);

        var address = await context
            .Database
            .SqlQuery<long>(
                $"SELECT `GraphAddress0` AS Value FROM `FixedProofs`")
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(7L, address);
        Assert.Contains(
            database.SchemaCommands,
            command => command.Sql.Contains(
                "`GraphAddress0` bigint",
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Preserves fixed binary host and proof bytes in direct and retry-buffered EF reads.</summary>
    [Theory]
    [MemberData(nameof(BinaryReadModes))]
    public async Task InsertRangeAsync_DefaultBinary16Transport_PreservesHostAndProofByteArrays(
        string target,
        bool buffered,
        bool tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider =>
            {
                provider.UseGraphs();

                if (buffered)
                {
                    provider.EnableRetryOnFailure();
                }
            });

        options.UseQueryTrackingBehavior(
            tracking
                ? QueryTrackingBehavior.TrackAll
                : QueryTrackingBehavior.NoTracking);

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<byte[]>(model, "binary(16)", "binary(16)", "binary(16)"),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var value = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        // Act
        await InsertRangeAsync(context, 0, value, operationCancellationToken: cancellationToken);
        var host = await context
            .Set<RangeA<byte[]>>()
            .SingleAsync(cancellationToken);

        var actualProof = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .SingleAsync(cancellationToken);

        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs`";
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var stored = new byte[16];
        var copied = reader.GetBytes(0, 0, stored, 0, stored.Length);

        // Assert
        Assert.Equal(
            buffered,
            context.Database.CreateExecutionStrategy()
                .RetriesOnFailure);

        Assert.Equal(value, host.Id);
        Assert.Equal(value, Assert.IsType<byte[]>(actualProof["GraphAddress1"]));
        Assert.Equal(Guid.Empty, Assert.IsType<Guid>(actualProof["PrivateVersion"]));
        Assert.Equal(
            tracking
                ? 2
                : 0,
            context
                .ChangeTracker
                .Entries()
                .Count());

        Assert.Equal(16, copied);
        Assert.Equal(value, stored);
        Assert.Equal("binary(16)", proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertRangeAsync_Char36ModelOption_PreservesByteKeysUnderTheRequiredBinary16DriverTransport(
        string target
    )
    {
        // Arrange
        await using var database = await _fixture.CreateEmptyDatabaseAsync(
            target,
            TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider => provider
                .DefaultGuidFormat(EntityFrameworkCore.MySql.MySqlGuidFormat.Char36)
                .UseGraphs());

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<byte[]>(model, "binary(16)", "binary(16)", "binary(16)"),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString);

        _output.WriteLine("Model GUID storage=Char36; actual driver GuidFormat={0}", transport.GuidFormat);
        byte[] value = [7, 7, 7, 7, 7, 7, 7, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        // Act
        await InsertRangeAsync(context, 0, value, operationCancellationToken: TestContext.Current.CancellationToken);
        var host = await context
            .Set<RangeA<byte[]>>()
            .AsNoTracking()
            .SingleAsync(
                TestContext.Current.CancellationToken);

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var stored = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .AsNoTracking()
            .Select(row => EF.Property<byte[]>(row, "GraphAddress1"))
            .SingleAsync(
                TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(value, host.Id);
        Assert.Equal(value, stored);
        Assert.Equal(16, stored.Length);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertRangeAsync_ConvertedFamilyAddresses_UseTheSameActualModelProviderConversion(
        string target
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigureRange<long>(model, "varchar(16)", "varchar(64)", "varchar(64)");
                model
                    .Entity<RangeA<long>>()
                    .Property(row => row.Id)
                    .HasConversion<string>();

                model
                    .Entity<RangeB<long>>()
                    .Property(row => row.Id)
                    .HasConversion<string>();

                model
                    .Entity<RangeNode<long>>()
                    .Property(row => row.GraphId)
                    .HasConversion<string>();
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);

        // Act
        await InsertRangeAsync(context, 0, 12345L, operationCancellationToken: TestContext.Current.CancellationToken);
        await InsertRangeAsync(
            context,
            1,
            long.MaxValue,
            operationCancellationToken: TestContext.Current.CancellationToken);

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var actual = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .AsNoTracking()
            .OrderBy(row => EF.Property<byte>(row, "GraphAddress0"))
            .Select(row => EF.Property<long>(row, "GraphAddress1"))
            .ToArrayAsync(
                TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new[] { 12345L, long.MaxValue }, actual);
        Assert.Equal("varchar(64)", proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(GuidCases))]
    public async Task InsertRangeAsync_GuidFamilyStorageAndNativeTextCollations_PreserveTheActualTypedValues(
        string target,
        string storeType
    )
    {
        // Arrange
        var native = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target);

        if (storeType == "uuid"
            && !native.IsMariaDb)
        {
            GraphNativeUuidFixture.AssertUnsupported(
                native,
                model => ConfigureRange<Guid>(model, storeType, storeType, storeType));

            return;
        }

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<Guid>(model, storeType, storeType, storeType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var value = Guid.Parse("80cb941b-9ba4-4c8c-b0f2-1eecb6d3d8a7");

        // Act
        await InsertRangeAsync(context, 0, value, operationCancellationToken: TestContext.Current.CancellationToken);
        var host = await context
            .Set<RangeA<Guid>>()
            .AsNoTracking()
            .SingleAsync(
                TestContext.Current.CancellationToken);

        var proof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var stored = await context
            .Set<Dictionary<string, object>>(proof.Name)
            .AsNoTracking()
            .Select(row => EF.Property<Guid>(row, "GraphAddress1"))
            .SingleAsync(
                TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(value, host.Id);
        Assert.Equal(value, stored);
        Assert.Equal(storeType, proof.FindProperty("GraphAddress1")!.GetColumnType());
    }

    [Theory]
    [MemberData(nameof(WorksetCases))]
    public async Task OpenAsync_ActualChar36OperationalTransport_ExecutesTemporaryAndInstalledWorksets(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider => provider
                .DefaultGuidFormat(EntityFrameworkCore.MySql.MySqlGuidFormat.Char36)
                .UseGraphs());

        await using var context = new NativeContext(options.Options)
        {
            Configuration = model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("NeutralWork"));
                }
            },
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(new NativeGraphInstance { Id = 7 });
        context.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        // Act
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        await using var workset = installed
            ? await MySqlGraphInstalledWorkset<long>.CreateAsync(session, GraphInstanceKey.Of(7L), cancellationToken)
            : await MySqlGraphTemporaryWorkset<long>.CreateAsync(session, GraphInstanceKey.Of(7L), cancellationToken);

        await workset.SeedAsync(1, cancellationToken);
        var first = await GraphTemporaryWorksetTests.DrainAsync(workset, 2, cancellationToken);
        var added = await workset.AddNextBatchAsync(new long[] { 2, 2 }, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);
        var second = await GraphTemporaryWorksetTests.DrainAsync(workset, 2, cancellationToken);

        // WHY: The Act phase deliberately closes workset and session before Assert.Equal(new long[] { 1 }, first);
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.Equal(new long[] { 1 }, first);
        Assert.Equal(1, added);
        Assert.True(advanced);
        Assert.Equal(new long[] { 2 }, second);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(RepresentationCases))]
    public async Task InsertRangeAsync_NativeFamilyColumns_RoundTripTheFullRequiredWidthOrPrecision(
        string target,
        string representation
    )
    {
        // Arrange
        var first = representation switch
        {
            "varchar" => "varchar(16)",
            "char" => "char(8)",
            "binary" => "varbinary(16)",
            "fixedbinary" => "binary(8)",
            "decimal" => "decimal(10,2)",
            "unsigned" => "decimal(10,2) unsigned",
            "mixedsign" => "decimal(10,2) unsigned",
            "bit" => "bit(8)",
            _ => "datetime(3)",
        };

        var second = representation switch
        {
            "varchar" => "varchar(64)",
            "char" => "char(16)",
            "binary" => "varbinary(64)",
            "fixedbinary" => "binary(12)",
            "decimal" => "decimal(10,4)",
            "unsigned" => "decimal(10,4) unsigned",
            "mixedsign" => "decimal(10,4)",
            "bit" => "bit(16)",
            _ => "datetime(6)",
        };

        var joined = representation switch
        {
            "char" => "varchar(16)",
            "decimal" => "decimal(12,4)",
            "unsigned" => "decimal(12,4) unsigned",
            "mixedsign" => "decimal(12,4)",
            "fixedbinary" => "varbinary(12)",
            _ => second,
        };

        Action<ModelBuilder> configure = representation switch
        {
            "varchar" or "char" => model => ConfigureRange<string>(model, first, second, second),
            "binary" or "fixedbinary" => model => ConfigureRange<byte[]>(model, first, second, second),
            "decimal" or "unsigned" or "mixedsign" => model => ConfigureRange<decimal>(model, first, second, joined),
            "bit" => model => ConfigureRange<ulong>(model, first, second, joined),
            _ => model => ConfigureRange<DateTime>(model, first, second, joined),
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        object[] values = representation switch
        {
            "varchar" => [new string('x', 16), new string('y', 64)],
            "char" => [new string('x', 8), new string('y', 16)],
            "binary" =>
            [
                Enumerable
                    .Repeat((byte)7, 16)
                    .ToArray(),
                Enumerable
                    .Repeat((byte)8, 64)
                    .ToArray(),
            ],
            "fixedbinary" =>
            [
                new byte[]
                {
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    0,
                },
                new byte[]
                {
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    7,
                    0,
                    0,
                    0,
                    0,
                    0,
                },
            ],
            "decimal" or "unsigned" => [99999999.99m, 0.0001m],
            "mixedsign" => [99999999.99m, -0.0001m],
            "bit" => [255UL, 65535UL],
            _ =>
            [
                new DateTime(2026, 10, 30, 12, 0, 0).AddTicks(1230000),
                new DateTime(2026, 10, 30, 12, 0, 1).AddTicks(6543210),
            ],
        };

        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);

        // Act
        await InsertRangeAsync(
            context,
            0,
            values[0],
            operationCancellationToken: TestContext.Current.CancellationToken);

        await InsertRangeAsync(
            context,
            1,
            values[1],
            operationCancellationToken: TestContext.Current.CancellationToken);

        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs` ORDER BY `GraphAddress0`";
        await using var reader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        List<object> actual = [];
        var modelType = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeA")
            .FindProperty("Id")!.ClrType;

        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            actual.Add(ReadNativeValue(reader, modelType));
        }

        // WHY: Close reader before reusing the same native command/connection for query.CommandText = "SELECT `Id`
        // FROM `RangeA`";; delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await reader.DisposeAsync();

        // WHY: UNION coerces fixed widths and BIT result metadata before the test can observe
        // either actual source domain. Separate physical reads provide an unmodified oracle.
        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var firstSource = await ReadSourceAsync(operationCancellationToken: TestContext.Current.CancellationToken);
        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var secondSource = await ReadSourceAsync(operationCancellationToken: TestContext.Current.CancellationToken);
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1)
        """;

        await using var equalityReader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await equalityReader.ReadAsync(TestContext.Current.CancellationToken);
        var sourceEquality = equalityReader.GetBoolean(0);
        var proofEquality = equalityReader.GetBoolean(1);

        // WHY: Close equalityReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await equalityReader.DisposeAsync();
        query.CommandText = """
        SELECT DATA_TYPE FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'RangeProofs' AND COLUMN_NAME = 'GraphAddress1'
        """;

        var physicalType = await query.ExecuteScalarAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, actual.Count);
        Assert.Equal(values[0], firstSource);
        Assert.Equal(values[1], secondSource);
        Assert.Equal(firstSource, actual[0]);
        Assert.Equal(secondSource, actual[1]);
        Assert.False(sourceEquality);
        Assert.Equal(sourceEquality, proofEquality);
        var ddl = string.Join("\n", database.SchemaCommands.Select(command => command.Sql));
        Assert.Contains($$"""`GraphAddress1` {{joined}}""", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            representation switch
            {
                "varchar" or "char" => "varchar",
                "binary" or "fixedbinary" => "varbinary",
                "decimal" or "unsigned" or "mixedsign" => "decimal",
                "bit" => "bit",
                _ => "datetime",
            },
            physicalType);

        return;

        async Task<object> ReadSourceAsync(
            CancellationToken operationCancellationToken
        )
        {
            // WHY: Every local source read is awaited before the captured command leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            await using var sourceReader = await query.ExecuteReaderAsync(operationCancellationToken);
            await sourceReader.ReadAsync(operationCancellationToken);

            return ReadNativeValue(sourceReader, modelType);
        }
    }

    [Theory]
    [MemberData(nameof(CharacterCases))]
    public async Task InsertRangeAsync_CharacterFamily_PreservesActualNativeEqualityAcrossPaddingModes(
        string target,
        bool fullPadding,
        bool noPadCollation
    )
    {
        // Arrange
        var native = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target);

        var noPad = native.IsMariaDb
            ? "utf8mb4_unicode_nopad_ci"
            : "utf8mb4_0900_ai_ci";

        var collation = noPadCollation
            ? noPad
            : "utf8mb4_unicode_ci";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, "char(8)", "char(16)", "char(16)", collation),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.CommandText = fullPadding
            ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',PAD_CHAR_TO_FULL_LENGTH')"
            : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'PAD_CHAR_TO_FULL_LENGTH', '')";

        await query.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        // Act
        await InsertRangeAsync(
            context,
            0,
            "shared ",
            operationCancellationToken: TestContext.Current.CancellationToken);

        await InsertRangeAsync(context, 1, "shared", operationCancellationToken: TestContext.Current.CancellationToken);
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b
        WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1), (SELECT CHAR_LENGTH(`Id`)
        FROM `RangeA`), (SELECT CHAR_LENGTH(`Id`) FROM `RangeB`)
        """;

        await using var reader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);
        var sourceEquality = reader.GetBoolean(0);
        var proofEquality = reader.GetBoolean(1);
        var firstLength = reader.GetInt32(2);
        var secondLength = reader.GetInt32(3);

        // Assert
        Assert.Equal(sourceEquality, proofEquality);
        Assert.Equal(
            fullPadding
                ? 8
                : 6,
            firstLength);

        Assert.Equal(
            fullPadding
                ? 16
                : 6,
            secondLength);
    }

    private static async Task InsertRangeAsync(
        NativeContext context,
        byte kind,
        object value,
        CancellationToken operationCancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        // WHY: Parameters exercise the generated native type without SQL-literal rounding or escaping.
        var source = kind == 0
            ? "RangeA"
            : "RangeB";

        command.CommandText = $$"""
            INSERT INTO `RangeProofs` (`GraphAddress0`, `GraphAddress1`, `PrivateVersion`) SELECT @kind, `Id`,
            @version FROM `{{source}}`
            """;

        Add("@kind", kind);
        var mapping = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == source)
            .FindProperty("Id")!.GetRelationalTypeMapping();

        Add("@value", mapping.Converter?.ConvertToProvider(value) ?? value, mapping.DbType);
        var version = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs")
            .FindProperty("PrivateVersion")!.GetRelationalTypeMapping();

        Add("@version", version.Converter?.ConvertToProvider(Guid.Empty) ?? Guid.Empty, version.DbType);
        var proofSql = command.CommandText;
        command.CommandText = $$"""INSERT INTO `{{source}}` (`Id`) VALUES (@value)""";
        await PrepareFixtureCommandAsync(command, operationCancellationToken: operationCancellationToken);
        await command.ExecuteNonQueryAsync(operationCancellationToken);
        command.CommandText = proofSql;
        await PrepareFixtureCommandAsync(command, operationCancellationToken: operationCancellationToken);
        await command.ExecuteNonQueryAsync(operationCancellationToken);

        return;

        void Add(
            string name,
            object parameterValue,
            DbType? dbType = null
        )
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = parameterValue;

            if (dbType is { } actualType)
            {
                parameter.DbType = actualType;
            }

            command.Parameters.Add(parameter);
        }
    }

    private static async Task PrepareFixtureCommandAsync(
        DbCommand command,
        CancellationToken operationCancellationToken
    )
    {
        // WHY: This fixture checks stored representation, not the connector's text-literal
        // serializer. Binary protocol keeps Guid bytes intact under NO_BACKSLASH_ESCAPES.
        await command.PrepareAsync(operationCancellationToken);

        if (command is not MySqlCommand { IsPrepared: true })
        {
            throw new InvalidOperationException("The schema fixture requires an actual prepared native statement.");
        }
    }

    private static async Task<FiniteProofObservation> ObserveFiniteProofAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        // WHY: These observations also run inside an existing Host transaction. The
        // raw fixture reader must borrow that exact transaction rather than ignore it.
        query.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var first = await query.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native finite source did not return its actual stored text.");

        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var second = await query.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The second native finite source did not return its stored text.");

        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs` ORDER BY `GraphAddress0`";
        await using var valuesReader = await query.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await valuesReader.ReadAsync(cancellationToken))
        {
            values.Add(valuesReader.GetString(0));
        }

        // WHY: Close valuesReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await valuesReader.DisposeAsync();
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1)
        """;

        await using var comparison = await query.ExecuteReaderAsync(cancellationToken);
        await comparison.ReadAsync(cancellationToken);
        var sourceEquality = comparison.GetBoolean(0);
        var storedEquality = comparison.GetBoolean(1);

        // WHY: Close comparison before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await comparison.DisposeAsync();
        query.CommandText = """
        SELECT DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, COLLATION_NAME FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'RangeProofs' AND COLUMN_NAME = 'GraphAddress1'
        """;

        await using var column = await query.ExecuteReaderAsync(cancellationToken);

        if (!await column.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The native catalog did not return the actual finite proof column.");
        }

        return new FiniteProofObservation(
            first,
            second,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            values.ToArray(),
            sourceEquality,
            storedEquality,
            column.GetString(0),
            column.GetInt64(1),
            column.IsDBNull(2)
                ? null
                : column.GetString(2));
    }

    private static object ReadNativeValue(
        DbDataReader reader,
        Type modelType
    )
    {
        if (modelType == typeof(byte[]))
        {
            // WHY: The driver exposes some 16-byte columns as Guid under Binary16 transport.
            // GetBytes observes the actual column bytes without a Guid endian reinterpretation.
            var length = checked((int)reader.GetBytes(0, 0, null, 0, 0));
            var bytes = new byte[length];
            reader.GetBytes(0, 0, bytes, 0, length);

            return bytes;
        }

        return reader.GetValue(0);
    }

    private static void AssertError(
        Exception? failure,
        int expected
    )
    {
        if (expected == 0)
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(
                expected,
                Assert.IsType<MySqlException>(failure)
                    .Number);
        }
    }

    private static void ConfigureDomain(
        ModelBuilder model,
        string variant
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<FamilyA>()
            .ToTable("FamilyA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyB>()
            .ToTable("FamilyB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyMapped>()
            .ToTable("FamilyMapped")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Kind,
                row.Flavor,
                row.Id,
            });

        model
            .Entity<FamilyNode>()
            .ToTable("FamilyNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        var key = GraphKey.Components(
            (FamilyKey value) => new
            {
                value.Kind,
                value.Flavor,
                value.Id,
            },
            parts => new FamilyKey(parts.Kind, parts.Flavor, parts.Id));

        model.HasGraph<FamilyGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<FamilyA>(source =>
            {
                if (variant is "mixed")
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            row.Flavor,
                            row.Id,
                        });
                }
                else if (variant is "correlated")
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            Flavor = (byte)1,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }

                source.PrivateProofs(proof => proof
                    .Version()
                    .ToTable("LocalAProofs"));
            });

            graph.Instances<FamilyB>(source =>
            {
                if (variant is "mixed")
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
            });

            if (variant is "allmapped")
            {
                graph.Instances<FamilyMapped>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            row.Flavor,
                            row.Id,
                        }));
            }

            graph.Nodes<FamilyNode>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Flavor,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("FamilyProofs"));
        });
    }

    private static void ConfigureRange<T>(
        ModelBuilder model,
        string first,
        string second,
        string joined,
        string collation = "utf8mb4_unicode_ci",
        bool globalProof = true
    )
        where T : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation(collation);

        model
            .Entity<RangeA<T>>()
            .ToTable("RangeA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeA<T>>()
            .Property(row => row.Id)
            .HasColumnType(first)
            .ValueGeneratedNever();

        model
            .Entity<RangeB<T>>()
            .ToTable("RangeB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeB<T>>()
            .Property(row => row.Id)
            .HasColumnType(second)
            .ValueGeneratedNever();

        model
            .Entity<RangeNode<T>>()
            .ToTable("RangeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeNode<T>>()
            .Property(row => row.GraphId)
            .HasColumnType(joined)
            .IsRequired();

        var key = GraphKey.Components(
            (RangeKey<T> value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new RangeKey<T>(parts.Kind, parts.Id));

        model.HasGraph<RangeGraph<T>>(graph =>
        {
            graph.IsDirected();
            graph.Instances<RangeA<T>>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)0,
                    row.Id,
                }));

            graph.Instances<RangeB<T>>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)1,
                    row.Id,
                }));

            graph.Nodes<RangeNode<T>>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            if (globalProof)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("RangeProofs"));
            }
        });
    }

    private sealed record FiniteProofObservation(
        string FirstSource,
        string SecondSource,
        string[] Values,
        bool SourceEquality,
        bool StoredEquality,
        string DataType,
        long Capacity,
        string? Collation
    );

    public readonly record struct FamilyKey(
        byte Kind,
        byte Flavor,
        long Id
    );

    public sealed class FamilyGraph : GraphAccess<FamilyKey, long>;

    public sealed class FixedGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyA
    {
        public byte Flavor { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyB
    {
        public byte Kind { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyMapped
    {
        public byte Kind { get; set; }
        public byte Flavor { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyNode
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public byte Flavor { get; set; }
        public long GraphId { get; set; }
    }

    public readonly record struct RangeKey<T>(
        byte Kind,
        T Id
    )
        where T : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeGraph<T> : GraphAccess<RangeKey<T>, long>
        where T : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeA<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeB<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeNode<T>
        where T : notnull
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public T GraphId { get; set; } = default!;
    }
}
