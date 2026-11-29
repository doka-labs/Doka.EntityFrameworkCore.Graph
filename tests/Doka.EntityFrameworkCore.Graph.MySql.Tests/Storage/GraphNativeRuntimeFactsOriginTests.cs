namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies each authoritative runtime reader independently of Host result substitution.</summary>
public sealed class GraphNativeRuntimeFactsOriginTests
{
    private const string CatalogSql = """
        SELECT TABLE_NAME
        FROM information_schema.TABLES
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @catalogTable
        """;

    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeRuntimeFactsOriginTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets all selected native readers with suppression, SQL rewriting and genuine wrapping.</summary>
    public static TheoryData<string, string, string> Profiles
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var reader in new[] { "runtime", "state", "engine" })
                {
                    foreach (var mode in new[] { "suppress", "rewrite", "wrap" })
                    {
                        result.Add(targets[index].Alias, reader, mode);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Gets actual final creation and execution mutations of every sealed native parameter facet.</summary>
    public static TheoryData<string, string, string> ParameterProfiles
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var stage in new[] { "initialized", "executing" })
                {
                    foreach (var facet in new[]
                        {
                            "count",
                            "name",
                            "db-type",
                            "native-type",
                            "direction",
                            "size",
                            "precision",
                            "scale",
                            "nullability",
                        })
                    {
                        result.Add(targets[index].Alias, stage, facet);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Decodes only the original native projection and preserves the returned reader's cleanup.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task OpenAsync_RuntimeFacts_RequireNativeOriginAndPreserveActualWrappedCleanup(
        string target,
        string reader,
        string mode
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

        using var synthetic = Synthetic(reader, database.Name);
        var callback = new Substitution(reader, mode, synthetic);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var completed = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (reader == "state")
            {
                await using var readScope = await MySqlGraphReadScope.OpenAsync(
                    binding,
                    execution,
                    true,
                    cancellationToken);

                callback.HealthSql = GraphNativeTransactionOracle.HealthSql(readScope.Lease);
                callback.Armed = true;
                var state = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(
                    readScope.Lease,
                    execution,
                    cancellationToken);

                completed = state.Active && state.Database == database.Name;
            }
            else
            {
                callback.Armed = reader == "runtime";
                await using var session = await MySqlGraphSession.OpenAsync(
                    binding,
                    execution,
                    true,
                    cancellationToken);

                if (reader == "engine")
                {
                    callback.Armed = true;
                    var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
                        ?? throw new InvalidOperationException("The actual instance table is not mapped.");

                    await session.RuntimeFacts.EnsureTransactionalAsync(session, [metadata], cancellationToken);
                }

                completed = session.RuntimeFacts.Database == database.Name;
            }
        });

        await using var native = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        native.Transaction = host.GetDbTransaction();
        native.CommandText = GraphNativeTransactionOracle.ActiveSql(native.Connection!);
        var active = Convert.ToInt64(await native.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        var sameHost = ReferenceEquals(host, context.Database.CurrentTransaction);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(sameHost);
        Assert.Equal(1L, active);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (mode == "wrap")
        {
            Assert.Null(failure);
            Assert.True(completed);
            Assert.True(
                Assert.IsType<MySqlDataReader>(callback.NativeReader)
                    .IsClosed);

            var wrapper = Assert.IsType<Reader>(callback.Wrapper);
            Assert.True(wrapper.Disposed);
            Assert.Equal(0, wrapper.ReadCalls);
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.QualificationUndetermined,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.False(completed);

            if (mode == "suppress")
            {
                Assert.True(callback.SyntheticReader?.IsClosed);
            }
        }
    }

    /// <summary>Uses the actual converted native catalog parameter without reevaluating its converter.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadNativeMetadataAsync_CatalogStringParameterConversion_OccursOnceBeforeNativeExecution(
        string target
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

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var readScope = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        var original = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native text mapping is absent.");

        var counter = new ConversionCounter();
        var converter = new ValueConverter<string, string>(value => counter.Convert(value), value => value);
        var mapping = original.WithComposedConverter(converter) as RelationalTypeMapping
            ?? throw new InvalidOperationException("The composed native text mapping is absent.");

        // Act
        var dispatched = await MySqlGraphCommand.ReadNativeMetadataAsync(
            readScope.Lease,
            execution,
            CatalogSql,
            [new MySqlGraphParameter("catalogTable", mapping, "source-table", false)],
            cancellationToken);

        await using var returned = dispatched.Reader;
        var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
        var found = await native.ReadAsync(cancellationToken);
        var actual = found
            ? native.GetString(0)
            : null;

        var extra = await native.ReadAsync(cancellationToken);

        // WHY: The Act phase deliberately closes returned before Assert.Equal(1, counter.Calls); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await returned.DisposeAsync();

        // Assert
        Assert.Equal(1, counter.Calls);
        Assert.True(found);
        Assert.Equal("NativeGraphs", actual);
        Assert.False(extra);
        Assert.True(native.IsClosed);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects observable final native parameter changes before catalog result transfer.</summary>
    [Theory]
    [MemberData(nameof(ParameterProfiles))]
    public async Task ReadNativeMetadataAsync_FinalCatalogParameterFacet_ChangesCannotReachNativeExecution(
        string target,
        string stage,
        string facet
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

        var mutation = new ParameterMutation(stage, facet);
        await using var context = database.CreateContext(interceptor: mutation);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var readScope = await MySqlGraphReadScope.OpenAsync(binding, execution, true, cancellationToken);
        var mapping = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native text mapping is absent.");

        var transferred = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            var dispatched = await MySqlGraphCommand.ReadNativeMetadataAsync(
                readScope.Lease,
                execution,
                CatalogSql,
                [new MySqlGraphParameter("catalogTable", mapping, "NativeGraphs", false)],
                cancellationToken);

            await using var unexpected = dispatched.Reader;
            transferred = true;
        });

        // WHY: The Act phase deliberately closes readScope before await using var native = context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await readScope.DisposeAsync();
        await using var native = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        native.Transaction = host.GetDbTransaction();
        native.CommandText = GraphNativeTransactionOracle.ActiveSql(native.Connection!);
        var active = Convert.ToInt64(await native.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        // Assert
        Assert.Equal(1, mutation.Calls);
        Assert.True(mutation.NativeCommand);
        Assert.NotNull(mutation.Before);
        Assert.NotNull(mutation.After);
        Assert.NotEqual(mutation.Before, mutation.After);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(transferred);
        Assert.Equal(0, mutation.Executed);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(1L, active);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static DataTable Synthetic(
        string reader,
        string database
    )
    {
        var result = new DataTable();

        if (reader == "runtime")
        {
            result.Columns.Add("Version", typeof(string));
            result.Columns.Add("Database", typeof(string));
            result.Columns.Add("PageSize", typeof(long));
            result.Rows.Add("99.0-MariaDB", database, 16384L);
        }
        else if (reader == "state")
        {
            result.Columns.Add("Active", typeof(bool));
            result.Columns.Add("Database", typeof(string));
            result.Rows.Add(true, database);
        }
        else
        {
            result.Columns.Add("Ordinal", typeof(int));
            result.Columns.Add("Engine", typeof(string));
            result.Rows.Add(0, "InnoDB");
        }

        return result;
    }

    private sealed class ConversionCounter
    {
        internal int Calls { get; private set; }

        internal string Convert(
            string value
        )
        {
            Calls++;

            return value == "source-table"
                ? "NativeGraphs"
                : throw new InvalidOperationException("The actual catalog converter received another model value.");
        }
    }

    private sealed class ParameterMutation : DbCommandInterceptor
    {
        private readonly string _facet;
        private readonly string _stage;

        public ParameterMutation(
            string stage,
            string facet
        )
        {
            _stage = stage;
            _facet = facet;
        }

        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal object? Before { get; private set; }
        internal object? After { get; private set; }
        internal int Executed { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized"
                && result.CommandText == CatalogSql)
            {
                Mutate(result);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_stage == "executing"
                && command.CommandText == CatalogSql)
            {
                Mutate(command);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == CatalogSql)
            {
                Executed++;
            }

            return ValueTask.FromResult(result);
        }

        private void Mutate(
            DbCommand command
        )
        {
            Calls++;
            NativeCommand = command is MySqlCommand;
            var parameter = command.Parameters[0] as MySqlParameter
                ?? throw new InvalidOperationException("The actual catalog parameter is not native.");

            Before = ReadFacet(command, parameter);

            switch (_facet)
            {
                case "count":
                    command.Parameters.Add(new MySqlParameter("@unexpected", "extra"));
                    break;
                case "name":
                    parameter.ParameterName = "@redirectedCatalogTable";
                    break;
                case "db-type":
                    parameter.DbType = parameter.DbType == DbType.Int64
                        ? DbType.String
                        : DbType.Int64;

                    break;
                case "native-type":
                    parameter.MySqlDbType = parameter.MySqlDbType == MySqlDbType.String
                        ? MySqlDbType.VarChar
                        : MySqlDbType.String;

                    break;
                case "direction":
                    parameter.Direction = ParameterDirection.InputOutput;
                    break;
                case "size":
                    parameter.Size = parameter.Size == 0
                        ? 1
                        : 0;

                    break;
                case "precision":
                    parameter.Precision = parameter.Precision == 0
                        ? (byte)1
                        : (byte)0;

                    break;
                case "scale":
                    parameter.Scale = parameter.Scale == 0
                        ? (byte)1
                        : (byte)0;

                    break;
                case "nullability":
                    parameter.IsNullable = !parameter.IsNullable;
                    break;
                default:
                    throw new InvalidOperationException("The actual parameter facet profile is absent.");
            }

            After = ReadFacet(command, parameter);
        }

        private object ReadFacet(
            DbCommand command,
            MySqlParameter parameter
        ) => _facet switch
        {
            "count" => command.Parameters.Count,
            "name" => parameter.ParameterName,
            "db-type" => parameter.DbType,
            "native-type" => parameter.MySqlDbType,
            "direction" => parameter.Direction,
            "size" => parameter.Size,
            "precision" => parameter.Precision,
            "scale" => parameter.Scale,
            "nullability" => parameter.IsNullable,
            _ => throw new InvalidOperationException("The actual parameter facet profile is absent."),
        };
    }

    private sealed class Substitution : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly string _reader;
        private readonly DataTable _synthetic;

        public Substitution(
            string reader,
            string mode,
            DataTable synthetic
        )
        {
            _reader = reader;
            _mode = mode;
            _synthetic = synthetic;
        }

        internal bool Armed { get; set; }
        internal string? HealthSql { get; set; }
        internal int Calls { get; private set; }
        internal DbDataReader? SyntheticReader { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }
        internal Reader? Wrapper { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Matches(command.CommandText)
                && _mode != "wrap")
            {
                Calls++;

                if (_mode == "suppress")
                {
                    SyntheticReader = _synthetic.CreateDataReader();

                    return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(SyntheticReader));
                }

                command.CommandText = "SELECT 1";
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Matches(command.CommandText)
                && _mode == "wrap")
            {
                Calls++;
                NativeReader = result;
                Wrapper = new Reader(result);

                return ValueTask.FromResult<DbDataReader>(Wrapper);
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            string sql
        ) => _reader switch
        {
            "runtime" => sql == "SELECT VERSION(), DATABASE(), @@innodb_page_size",
            "state" => sql == HealthSql,
            "engine" => sql.StartsWith("SELECT requested.Ordinal, actual.ENGINE FROM (", StringComparison.Ordinal),
            _ => false,
        };
    }

    private sealed class Reader : DbDataReader
    {
        private readonly DbDataReader _inner;

        public Reader(
            DbDataReader inner
        )
        {
            _inner = inner;
        }

        internal bool Disposed { get; private set; }
        internal int ReadCalls { get; private set; }
        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;

        public override object this[
            int ordinal
        ] => _inner[ordinal];

        public override object this[
            string name
        ] => _inner[name];

        public override bool Read()
        {
            ReadCalls++;

            return _inner.Read();
        }

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ReadCalls++;

            return _inner.ReadAsync(cancellationToken);
        }

        public override bool NextResult() => _inner.NextResult();

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => _inner.NextResultAsync(cancellationToken);

        public override bool GetBoolean(
            int ordinal
        ) => _inner.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => _inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetBytes(ordinal, offset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => _inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetChars(ordinal, offset, buffer, bufferOffset, length);

        public override string GetDataTypeName(
            int ordinal
        ) => _inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => _inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => _inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => _inner.GetDouble(ordinal);

        public override Type GetFieldType(
            int ordinal
        ) => _inner.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => _inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => _inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => _inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => _inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => _inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => _inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => _inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => _inner.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => _inner.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => _inner.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => _inner.IsDBNull(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)_inner).GetEnumerator();

        public override async ValueTask DisposeAsync()
        {
            try
            {
                Disposed = true;
                await _inner.DisposeAsync();
            }
            finally
            {
                await base.DisposeAsync();
            }
        }
    }
}
