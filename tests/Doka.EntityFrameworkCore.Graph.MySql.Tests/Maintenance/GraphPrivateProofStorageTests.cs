namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the native metadata authority used for installed private proof storage.</summary>
public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>Pairs Host syntax with genuine native constraints and deliberate representation drift.</summary>
    private static readonly (string Expected, string Installed, bool Equivalent)[] s_hostCheckRepresentations =
    [
        (" ( `HostNumber`\t >\n0 ) ", "`HostNumber` > 0", true),
        ("`hostnumber` > 0", "`HostNumber` > 0", true),
        ("`HostNumber` /* ordinary trivia */ > 0", "`HostNumber` > 0", true),
        ("`HostNumber` > 0", "`HostNumber` >= 0", false),
        ("`HostNumber` > 0", "`HostNumber` > 1", false),
        ("`OwnerAddress0` = 1", "`OwnerAddress0` = '1'", false),
        ("`HostNumber` = 1", "`HostNumber` = '1'", true),
        ("`HostNumber` > 0", "`TRUE` > 0", false),
        ("`TRUE` > 0", "TRUE > 0", false),
        ("`NULL` IS NOT NULL", "NULL IS NOT NULL", false),
        ("`OwnerAddress0` <> 'a b'", "`OwnerAddress0` <> 'ab'", false),
        ("`OwnerAddress0` <> 'A'", "`OwnerAddress0` <> 'a'", false),
        ("`OwnerAddress0` <> 'a\\\\b'", "`OwnerAddress0` <> 'ab'", false),
        ("`OwnerAddress0` <> 'a''b'", "`OwnerAddress0` <> 'ab'", false),
        ("`HostNumber` /*!100000 + 1 */ > 0", "`HostNumber` > 0", false),
        ("`HostNumber` > 0 AND (`TRUE` > 0 OR `NULL` > 0)",
            "(`HostNumber` > 0 AND `TRUE` > 0) OR `NULL` > 0", false),
        ("`OwnerAddress0` = CONVERT(X'6163636570746564' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            "`OwnerAddress0` = CONVERT(0x6163636570746564 USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            true),
        ("`OwnerAddress0` = CONVERT(X'6163636570746564' USING utf8mb4) COLLATE utf8mb4_unicode_ci",
            "`OwnerAddress0` = CONVERT(0x6163636570746564 USING utf8mb4) COLLATE utf8mb4_bin", false),
        ("""
            `OwnerAddress0` = CONVERT(CONVERT(X'6163636570746564' USING utf8mb3) USING utf8mb4)
            COLLATE utf8mb4_unicode_ci
            """,
            """
            `OwnerAddress0` = CONVERT(CONVERT(0x6163636570746564 USING utf8mb3) USING
            utf8mb4) COLLATE utf8mb4_unicode_ci
            """, true),
    ];

    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofStorageTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses actual selected profiles for the pinned mapping and native-printer probe.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Pairs real server profiles with actual text domains and caller SQL modes.</summary>
    public static TheoryData<string, string, string, string> GraphLiteralDomains
    {
        get
        {
            var result = new TheoryData<string, string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var domain in new[]
                    {
                        ("utf8mb4", "utf8mb4_unicode_ci"),
                        ("utf8mb4", "utf8mb4_bin"),
                        ("utf8mb3", "utf8mb3_general_ci"),
                        ("latin1", "latin1_swedish_ci"),
                    })
                {
                    foreach (var mode in new[] { "", "NO_BACKSLASH_ESCAPES", "ANSI_QUOTES,NO_BACKSLASH_ESCAPES" })
                    {
                        result.Add(target.Alias, domain.Item1, domain.Item2, mode);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Uses observable installed-shape changes on each actual selected native profile.</summary>
    public static TheoryData<string, string> InstalledShapes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var shape in new[]
                    {
                        "valid",
                        "default",
                        "generated",
                        "nullable",
                        "collation",
                        "extra-column",
                        "extra-check",
                        "foreign-action",
                    })
                {
                    result.Add(target.Alias, shape);
                }
            }

            return result;
        }
    }

    /// <summary>Pairs actual profiles with unrelated admitted Host additions to the owned private table.</summary>
    public static TheoryData<string, string> HostProducers
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var producer in new[] { "default", "computed", "nullable" })
                {
                    result.Add(target.Alias, producer);
                }
            }

            return result;
        }
    }

    /// <summary>Pairs actual profiles with Host CHECK spellings that keep the declared semantics.</summary>
    public static TheoryData<string, string, string> EquivalentHostCheckRepresentations
        => HostCheckRepresentations(true);

    /// <summary>Pairs actual profiles with Host CHECK spellings that drift from the declared semantics.</summary>
    public static TheoryData<string, string, string> ChangedHostCheckRepresentations => HostCheckRepresentations(false);

    /// <summary>Exercises ordinary Host literals under the actual caller modes and native catalog printer.</summary>
    public static TheoryData<string, string, string> HostCheckModes
    {
        get
        {
            var result = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { "", "NO_BACKSLASH_ESCAPES", "ANSI_QUOTES,NO_BACKSLASH_ESCAPES" })
                {
                    foreach (var value in new[] { "a\\b", "a'b", "\t x " })
                    {
                        result.Add(target.Alias, mode, value);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Pairs actual profiles with successful transfer and a real later constraint failure.</summary>
    public static TheoryData<string, bool> ColumnOwnershipCases
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Constant-only native charset conversion preserves both intended installed CHECK values.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CheckClauseAsync_ConstantCharsetConversion_PreservesMappingLiteralCheckRoundtrips(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigurePrinterProbe,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(PrinterValue))!;

        var property = entity.FindProperty(nameof(PrinterValue.Value))!;
        var mapping = property.GetRelationalTypeMapping();
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        const string tab = "\t";
        const string printable = "\\x09";
        var tabLiteral = mapping.GenerateSqlLiteral(tab);
        var printableLiteral = mapping.GenerateSqlLiteral(printable);
        var tabCheck = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), tab));

        var printableCheck = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), printable));

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `PrinterTab` (`Value` {{mapping.StoreType}} NOT NULL, CONSTRAINT `PrinterTabCheck`
            CHECK ({{tabCheck}})) ENGINE=InnoDB
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `PrinterPrintable` (`Value` {{mapping.StoreType}} NOT NULL, CONSTRAINT
            `PrinterPrintableCheck` CHECK ({{printableCheck}})) ENGINE=InnoDB
            """,
            cancellationToken);

        // Act
        var tabClause = await CheckClauseAsync(context, "PrinterTab", cancellationToken);
        var printableClause = await CheckClauseAsync(context, "PrinterPrintable", cancellationToken);
        var tabCreate = await ShowCreateAsync(context, "PrinterTab", cancellationToken);
        var printableCreate = await ShowCreateAsync(context, "PrinterPrintable", cancellationToken);
        var acceptedTab = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterTab` (`Value`) VALUES ({0})",
            [tab],
            cancellationToken));

        var acceptedPrintable = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterPrintable` (`Value`) VALUES ({0})",
            [printable],
            cancellationToken));

        var wrongTab = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterTab` (`Value`) VALUES ({0})",
            [printable],
            cancellationToken));

        var wrongPrintable = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `PrinterPrintable` (`Value`) VALUES ({0})",
            [tab],
            cancellationToken));

        var tabValue = await ScalarTextAsync(context, "SELECT HEX(`Value`) FROM `PrinterTab`", cancellationToken);
        var printableValue = await ScalarTextAsync(
            context,
            "SELECT HEX(`Value`) FROM `PrinterPrintable`",
            cancellationToken);

        // Assert
        Assert.NotEqual(tabLiteral, printableLiteral);
        Assert.StartsWith("_utf8mb4 X'", tabLiteral);
        Assert.StartsWith("_utf8mb4 X'", printableLiteral);
        var evidence = JsonSerializer.Serialize(
            new
            {
                tabLiteral,
                printableLiteral,
                tabCheck,
                printableCheck,
                tabClause,
                printableClause,
                tabCreate,
                printableCreate,
                tabAccepted = acceptedTab?.ToString(),
                printableAccepted = acceptedPrintable?.ToString(),
                tabRejected = wrongTab?.ToString(),
                printableRejected = wrongPrintable?.ToString(),
                tabValue,
                printableValue,
            });

        Assert.True(
            tabClause != printableClause
            && acceptedTab is null
            && acceptedPrintable is null
            && wrongTab is MySqlException
            && wrongPrintable is MySqlException,
            evidence);

        Assert.NotEqual(
            tabCreate
                .Replace("`PrinterTab`", "`PrinterPrintable`", StringComparison.Ordinal)
                .Replace("`PrinterTabCheck`", "`PrinterPrintableCheck`", StringComparison.Ordinal),
            printableCreate);

        Assert.IsType<MySqlException>(wrongTab);
        Assert.IsType<MySqlException>(wrongPrintable);
        Assert.Equal("09", tabValue);
        Assert.Equal("5C783039", printableValue);
        Assert.Equal(
            1L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `PrinterTab`",
                cancellationToken));

        Assert.Equal(
            1L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `PrinterPrintable`",
                cancellationToken));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>The actual Graph CHECK producer preserves values after real native installation.</summary>
    [Theory]
    [MemberData(nameof(GraphLiteralDomains))]
    public async Task ToString_GraphLiteral_ChecksPreserveActualNativeTextDomainsAndModes(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigurePrinterProbe(model);
                model
                    .HasCharSet(charset)
                    .UseCollation(collation);

                model
                    .Entity<PrinterValue>()
                    .Property(row => row.Value)
                    .HasMaxLength(512);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", [sqlMode], cancellationToken);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(PrinterValue))!;

        var property = entity.FindProperty(nameof(PrinterValue.Value))!;
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var values = new[]
        {
            "\t",
            "\\x09",
            "a'" + (char)0x0001 + "\\z",
            "plain'quote",
            "caf\u00e9",
            (char)0x0001 + "café",
            (char)0x0001 + new string('é', 300),
        };

        // Act
        for (var index = 0; index < values.Length; index++)
        {
            var table = $$"""GraphPrinter{{index.ToString(CultureInfo.InvariantCulture)}}""";
            var actual = values[index];
            var check = policy.ComponentLiteralCheckSql(
                (IConventionEntityType)entity,
                (IConventionProperty)property,
                new GraphConstantValue(typeof(string), actual));

            var mapping = property.GetRelationalTypeMapping();
            var address = context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                CREATE TABLE {{address}} (`Value` {{mapping.StoreType}} CHARACTER SET {{charset}} COLLATE
                {{collation}} NOT NULL, CONSTRAINT `{{table}}Check` CHECK ({{check}})) ENGINE=InnoDB
                """,
                cancellationToken);

            var accepted = await Record.ExceptionAsync(() => InsertPrinterValueAsync(
                context,
                table,
                actual,
                cancellationToken));

            var rejected = await Record.ExceptionAsync(() => InsertPrinterValueAsync(
                context,
                table,
                actual + "!",
                cancellationToken));

            var stored = await ScalarTextAsync(
                context,
                $$"""SELECT HEX(CONVERT(`Value` USING utf8mb4)) FROM {{address}}""",
                cancellationToken);

            var count = await MaintenanceFixture.ScalarAsync(
                context,
                $$"""SELECT COUNT(*) FROM {{address}}""",
                cancellationToken);

            // Assert
            var evidence = JsonSerializer.Serialize(
                new
                {
                    charset,
                    collation,
                    sqlMode,
                    index,
                    check,
                    accepted = accepted?.ToString(),
                    rejected = rejected?.ToString(),
                    stored,
                    count,
                });

            Assert.True(
                accepted is null
                && rejected is MySqlException
                && count == 1L
                && stored == Convert.ToHexString(Encoding.UTF8.GetBytes(actual)),
                evidence);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains the actual column's case comparison instead of imposing binary constant equality.</summary>
    [Theory]
    [MemberData(nameof(GraphLiteralDomains))]
    public async Task CreateCommand_GraphLiteral_ChecksRetainActualNativeCollationForDistinctText(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                ConfigurePrinterProbe(model);
                model
                    .HasCharSet(charset)
                    .UseCollation(collation);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", [sqlMode], cancellationToken);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(PrinterValue))!;

        var property = entity.FindProperty(nameof(PrinterValue.Value))!;
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var actual = (char)0x0001 + "café";
        var candidate = (char)0x0001 + "CAFÉ";
        var check = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), actual));

        var storage = $$"""`Value` varchar(64) CHARACTER SET {{charset}} COLLATE {{collation}} NOT NULL""";
        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `LiteralReference` ({{storage}})
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `LiteralChecked` ({{storage}},CONSTRAINT `LiteralCheckedCheck` CHECK ({{check}}))
            """,
            cancellationToken);

        await InsertPrinterValueAsync(context, "LiteralReference", actual, cancellationToken);
        await InsertPrinterValueAsync(context, "LiteralChecked", actual, cancellationToken);

        // Act
        long nativeMatches;
        bool nativePrepared;

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = "SELECT COUNT(*) FROM `LiteralReference` WHERE `Value`=@value";
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        "@value",
                        candidate,
                        false));

            await command.PrepareAsync(cancellationToken);
            nativePrepared = command is MySqlCommand { IsPrepared: true };
            nativeMatches = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);
        }

        var admitted = await Record.ExceptionAsync(() => InsertPrinterValueAsync(
            context,
            "LiteralChecked",
            candidate,
            cancellationToken));

        var count = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `LiteralChecked`",
            cancellationToken);

        // Assert
        Assert.True(nativePrepared);
        Assert.Equal(
            collation.EndsWith("_bin", StringComparison.Ordinal)
                ? 0L
                : 1L,
            nativeMatches);

        if (nativeMatches == 1)
        {
            Assert.Null(admitted);
        }
        else
        {
            Assert.Equal(
                MySqlTestSessionFacts.IsMariaDb(context)
                    ? 4025
                    : 3819,
                Assert.IsType<MySqlException>(admitted)
                    .Number);
        }

        Assert.Equal(1L + nativeMatches, count);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Only the complete actual private schema can qualify an already acquired native range.</summary>
    [Theory]
    [MemberData(nameof(InstalledShapes))]
    public async Task RequireAsync_PrivateQualifier_ComparesActualColumnsProducersConstraintsAndNativeFacets(
        string target,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureStorageModel(model, shape is "collation"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(StorageGraph));
        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = StoreObjectIdentifier.Table(
            binding.Source.Metadata.GetTableName()!,
            binding.Source.Metadata.GetSchema());

        var address = helper.DelimitIdentifier(table.Name, table.Schema);
        var version = binding.Components.Single(property => property.Name == "PrivateVersion");
        var versionColumn = helper.DelimitIdentifier(version.GetColumnName(table)!);
        var mapping = version.GetRelationalTypeMapping();
        var constant = mapping.GenerateSqlLiteral(Guid.Empty);

        if (shape is "default")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} ALTER COLUMN {{versionColumn}} SET DEFAULT {{constant}}""",
                cancellationToken);
        }
        else if (shape is "generated")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{address}} MODIFY {{versionColumn}} {{mapping.StoreType}} GENERATED ALWAYS AS
                ({{constant}}) STORED
                """,
                cancellationToken);
        }
        else if (shape is "nullable")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} MODIFY {{versionColumn}} {{mapping.StoreType}} NULL""",
                cancellationToken);
        }
        else if (shape is "collation")
        {
            var coordinate = binding.Address.Single(property => property.ClrType == typeof(string));
            var coordinateMapping = coordinate.GetRelationalTypeMapping();
            var coordinateColumn = helper.DelimitIdentifier(coordinate.GetColumnName(table)!);
            Assert.Equal("OwnerAddress0", coordinate.Name);
            Assert.Empty(binding.Source.Metadata.GetForeignKeys());
            Assert.Equal(
                "utf8mb4_unicode_ci",
                definition.Descriptor.NativeFacts!.Properties.Single(fact =>
                        fact.EntityName == binding.Source.Metadata.Name && fact.PropertyName == coordinate.Name)
                    .Collation);

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{address}} MODIFY {{coordinateColumn}} {{coordinateMapping.StoreType}}
                CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL
                """,
                cancellationToken);

            Assert.Equal(
                "utf8mb4_bin",
                await ScalarTextAsync(
                    context,
                    """
                    SELECT COLLATION_NAME
                    FROM information_schema.COLUMNS
                    WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='NativePrivateStorage' AND
                    COLUMN_NAME='OwnerAddress0'
                    """,
                    cancellationToken));
        }
        else if (shape is "extra-column")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} ADD `Unexpected` bigint NOT NULL DEFAULT 0""",
                cancellationToken);
        }
        else if (shape is "extra-check")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""ALTER TABLE {{address}} ADD CONSTRAINT `UnexpectedCheck` CHECK (`OwnerAddress0` <> '')""",
                cancellationToken);
        }
        else if (shape is "foreign-action")
        {
            var foreign = binding
                .Source
                .Metadata
                .GetForeignKeys()
                .Single();

            var principal = StoreObjectIdentifier.Table(
                foreign.PrincipalEntityType.GetTableName()!,
                foreign.PrincipalEntityType.GetSchema());

            var name = helper.DelimitIdentifier(foreign.GetConstraintName(table, principal)!);
            var changedName = helper.DelimitIdentifier("ChangedPrivateDeleteRule");
            var dependent = string.Join(
                ',',
                foreign.Properties.Select(property =>
                    helper.DelimitIdentifier(property.GetColumnName(table)!)));

            var targetColumns = string.Join(
                ',',
                foreign.PrincipalKey.Properties.Select(property =>
                    helper.DelimitIdentifier(property.GetColumnName(principal)!)));

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                ALTER TABLE {{address}} DROP FOREIGN KEY {{name}}, ADD CONSTRAINT {{changedName}} FOREIGN
                KEY ({{dependent}}) REFERENCES
                {{helper.DelimitIdentifier(principal.Name, principal.Schema)}} ({{targetColumns}}) ON DELETE
                CASCADE
                """,
                cancellationToken);

            Assert.Equal(
                "CASCADE",
                await ScalarTextAsync(
                    context,
                    """
                    SELECT DELETE_RULE
                    FROM information_schema.REFERENTIAL_CONSTRAINTS
                    WHERE CONSTRAINT_SCHEMA=DATABASE() AND TABLE_NAME='NativePrivateStorage' AND
                    CONSTRAINT_NAME='ChangedPrivateDeleteRule'
                    """,
                    cancellationToken));
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(definition.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            facts,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var columns = await MySqlGraphPrivateProofStorage.RequireAsync(
                frame,
                definition,
                binding,
                range,
                cancellationToken);
        });

        // Assert
        if (shape is "valid" or "default" or "extra-column")
        {
            Assert.Null(failure);
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            var unsupported = Assert.IsType<GraphQueryException>(failure);
            Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, unsupported.Reason);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Reads all declared native facets without inventing future private writer requirements.</summary>
    [Theory]
    [MemberData(nameof(HostProducers))]
    public async Task InspectHostAsync_ReadQualification_PreservesUnrelatedDeclaredHostFields(
        string target,
        string producer
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, producer),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Includes an admitted Host CHECK outside the Graph literal predicate grammar.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InspectHostAsync_DeclaredPrivateHost_CheckRetainsItsActualConstraintRepresentation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, "check"),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Accepts installed Host CHECK spellings whose tokens, literals and fields keep the declared
    /// semantics.</summary>
    [Theory]
    [MemberData(nameof(EquivalentHostCheckRepresentations))]
    public async Task InspectHostAsync_EquivalentHostCheckRepresentation_AcceptsTheInstalledCheck(
        string target,
        string expected,
        string installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, "check", expected, installed),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Rejects installed Host CHECK spellings that change a token, literal, field or executable
    /// comment.</summary>
    [Theory]
    [MemberData(nameof(ChangedHostCheckRepresentations))]
    public async Task InspectHostAsync_ChangedHostCheckRepresentation_RejectsTheInstalledCheck(
        string target,
        string expected,
        string installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, "check", expected, installed),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionRejected(
            inspection,
            failure,
            [GraphQueryFailureReason.UnsupportedCombination, GraphQueryFailureReason.QualificationUndetermined]);
    }

    /// <summary>Confirms installed enforcement and preserves ordinary string bytes during qualification.</summary>
    [Theory]
    [MemberData(nameof(HostCheckModes))]
    public async Task Contains_Host_CheckModesPreserveStringContentsAndIdentifierKind(
        string target,
        string mode,
        string rejectedValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var identifier = mode.Contains("ANSI_QUOTES", StringComparison.Ordinal)
            ? "\"OwnerAddress0\""
            : "`OwnerAddress0`";

        var value = mode.Contains("NO_BACKSLASH_ESCAPES", StringComparison.Ordinal)
            ? rejectedValue
            : rejectedValue.Replace("\\", "\\\\", StringComparison.Ordinal);

        var sql = $$"""{{identifier}} <> '{{value.Replace("'", "''", StringComparison.Ordinal)}}'""";
        var mariaDb = MariaDbTarget
            .Selected()
            .Single(item => item.Alias == target)
            .IsMariaDb;

        var installed = mariaDb
            ? sql
            : $$"""
            {{identifier}} <> '{{rejectedValue
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("'", "''", StringComparison.Ordinal)}}'
            """;

        var installationMode = mariaDb
            ? mode
            : string.Join(
                ',',
                mode
                    .Split(',')
                    .Where(part =>
                        part is not "NO_BACKSLASH_ESCAPES"));

        // WHY: MySQL bugs #111892 and #112179 reparse CHECK DDL with different escaping rules.
        // Install equivalent Host semantics under the DDL-safe mode, then qualify under the requested mode.
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(
                target,
                "check",
                sql,
                installed,
                mode,
                rejectedValue,
                installationMode),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Transfers qualified domains and releases them when a subsequent schema check fails.</summary>
    [Theory]
    [MemberData(nameof(ColumnOwnershipCases))]
    public async Task RequireAsync_QualifiedColumnDomains_PreserveTransferAndFailureOwnership(
        string target,
        bool extraCheck
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureStorage,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (extraCheck)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                ALTER TABLE `NativePrivateStorage` ADD CONSTRAINT `UnexpectedColumnOwnerCheck` CHECK
                (`OwnerAddress0` <> '')
                """,
                cancellationToken);
        }

        var definition = GraphBinding.Create(context, typeof(StorageGraph));
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, definition.Descriptor.Sources.Single());
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 100_000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            facts,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var observation = database.Probe.Observe();
        var before = execution.RetainedRecords
            ?? throw new InvalidOperationException("The actual retained-record budget is not active.");

        MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            columns = await MySqlGraphPrivateProofStorage.RequireAsync(
                frame,
                definition,
                binding,
                range,
                cancellationToken);
        });

        using var owned = columns;

        // Assert
        if (extraCheck)
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(columns);
            Assert.Equal(before, execution.RetainedRecords);
        }
        else
        {
            Assert.Null(failure);
            var actual = columns ?? throw new InvalidOperationException("The qualified native domains were lost.");
            actual.RequireCurrent(frame);
            Assert.Equal(before + 1L + range.Table.Properties.Length, execution.RetainedRecords);
            actual.Dispose();
            Assert.Equal(before, execution.RetainedRecords);
            Assert.Throws<ObjectDisposedException>(() => actual.RequireCurrent(frame));
            await frame.CompleteAsync(cancellationToken);
        }

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SELECT r.positionId, c.COLUMN_TYPE",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Rejects disabled native checks even when their declared expressions remain installed.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InspectHostAsync_InstalledPrivate_ChecksRequireActualNativeEnforcement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(
                target,
                "check",
                "`OwnerAddress0` <> 'blocked'",
                RejectedValue: "blocked",
                DisableChecks: true),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionRejected(inspection, failure, [GraphQueryFailureReason.QualificationUndetermined]);
    }

    private static TheoryData<string, string, string> HostCheckRepresentations(
        bool equivalent
    )
    {
        var result = new TheoryData<string, string, string>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];

            foreach (var (expected, installed, kept) in s_hostCheckRepresentations)
            {
                if (kept == equivalent)
                {
                    result.Add(target.Alias, expected, installed);
                }
            }
        }

        return result;
    }

    private static void ConfigureStorage(
        ModelBuilder model
    ) => ConfigureStorageModel(model, false);

    private static void ConfigureStorageModel(
        ModelBuilder model,
        bool filtered
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<StorageOwner>()
            .ToTable("PrivateStorageOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StorageOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StorageOwner>()
            .Property(row => row.Code)
            .HasMaxLength(96)
            .IsRequired();

        model.HasGraph<StorageGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<StorageOwner>(node =>
            {
                node
                    .HasNodeKey(row => row.Code)
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("NativePrivateStorage"));

                if (filtered)
                {
                    node.WhereSource(row => row.Id >= 0);
                }
            });
        });
    }

    private static async Task InsertPrinterValueAsync(
        NativeContext context,
        string table,
        string value,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $$"""
            INSERT INTO {{context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table)}} (`Value`)
            VALUES (@value)
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@value";
        parameter.Value = value;
        command.Parameters.Add(parameter);
        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static Task<string> CheckClauseAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    ) => ReadCheckClauseAsync(context, table, $$"""{{table}}Check""", true, cancellationToken);

    /// <summary>Reads the actual table-owned CHECK through the catalog relationship shared by both engines.</summary>
    internal static async Task<string> ReadCheckClauseAsync(
        NativeContext context,
        string table,
        string name,
        bool hexadecimal,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{(hexadecimal
                ? "HEX(c.CHECK_CLAUSE)"
                : "c.CHECK_CLAUSE")}}
            FROM information_schema.TABLE_CONSTRAINTS t JOIN information_schema.CHECK_CONSTRAINTS c ON
            c.CONSTRAINT_SCHEMA=t.CONSTRAINT_SCHEMA AND c.CONSTRAINT_NAME=t.CONSTRAINT_NAME
            WHERE t.TABLE_SCHEMA=DATABASE() AND t.TABLE_NAME=@table AND t.CONSTRAINT_TYPE='CHECK' AND
            t.CONSTRAINT_NAME=@constraint
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        var constraint = command.CreateParameter();
        constraint.ParameterName = "@constraint";
        constraint.Value = name;
        command.Parameters.Add(constraint);

        return (string)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("The genuine native CHECK metadata row is absent."));
    }

    private static async Task<string> ShowCreateAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SHOW CREATE TABLE {{context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table)}}
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.IsType<MySqlDataReader>(reader);
        Assert.True(await reader.ReadAsync(cancellationToken));
        var sql = reader.GetString(1);
        Assert.False(await reader.ReadAsync(cancellationToken));

        return sql;
    }

    private static async Task<string[]> ConstraintInventoryAsync(
        NativeContext context,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT CONSTRAINT_NAME,CONSTRAINT_TYPE
        FROM information_schema.TABLE_CONSTRAINTS
        WHERE TABLE_SCHEMA=COALESCE(@schema,DATABASE()) AND TABLE_NAME=@table
        ORDER BY CONSTRAINT_NAME,CONSTRAINT_TYPE
        """;

        var schema = command.CreateParameter();
        schema.ParameterName = "@schema";
        schema.Value = (object?)metadata.GetSchema() ?? DBNull.Value;
        command.Parameters.Add(schema);
        var table = command.CreateParameter();
        table.ParameterName = "@table";
        table.Value = metadata.GetTableName();
        command.Parameters.Add(table);
        List<string> rows = [];
        await using var owner = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(owner);
        Assert.Equal(2, native.FieldCount);

        while (await native.ReadAsync(cancellationToken))
        {
            rows.Add(native.GetString(1) + ":" + native.GetString(0));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return rows.ToArray();
    }

    private static async Task<string?> ScalarTextAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private static void ConfigurePrinterProbe(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<PrinterValue>()
            .ToTable("PrinterMappings")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PrinterValue>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<PrinterValue>()
            .Property(row => row.Value)
            .HasMaxLength(64)
            .IsRequired();
    }

    /// <summary>Supplies the actual pinned native string mapping used by the literal-generator probe.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PrinterValue
    {
        /// <summary>Gets or sets the physical fixture key.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual mapped text value.</summary>
        public string Value { get; set; } = string.Empty;
    }

    /// <summary>Uses optional private proof storage without a complete Host-read proof declaration.</summary>
    public sealed class StorageGraph : GraphAccess<long, string>;

    /// <summary>Supplies complete native owner identity for private schema qualification.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StorageOwner : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction during schema observation.</summary>
        public StorageOwner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the actual physical owner locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the selected native case-insensitive canonical owner key.</summary>
        public string Code { get; set; } = string.Empty;
    }
}
