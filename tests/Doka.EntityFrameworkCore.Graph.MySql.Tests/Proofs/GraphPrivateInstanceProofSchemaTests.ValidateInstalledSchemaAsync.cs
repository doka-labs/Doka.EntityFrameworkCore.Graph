namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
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
        var failure = await Record.ExceptionAsync(async ()
            => await MySqlGraphWorksetModelPolicy.ValidateInstalledSchemaAsync(session, cancellationToken));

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        var failure = await Record.ExceptionAsync(async ()
            => await MySqlGraphWorksetModelPolicy.ValidateInstalledSchemaAsync(session, cancellationToken));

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
}
