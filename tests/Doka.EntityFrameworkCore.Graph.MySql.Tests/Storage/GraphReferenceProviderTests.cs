namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphReferenceProviderTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphReferenceProviderTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InGraph_BorrowedConnectionAndDataSourceRoutes_UseTheActualSelectedNativeConnection(
        bool dataSource
    )
    {
        // Arrange
        const string connectionString = "Server=127.0.0.1;Database=GraphReferences;UserID=offline;GuidFormat=Binary16;";
        using var borrowed = new MySqlConnection(connectionString);
        using var source = new MySqlDataSourceBuilder(connectionString).Build();
        var builder = new DbContextOptionsBuilder<NativeContext>();
        var version = MySqlServerVersion.MariaDb(new Version(12, 3, 3));

        if (dataSource)
        {
            builder.UseMySql(source, version, native => native.UseGraphs());
        }
        else
        {
            builder.UseMySql(borrowed, version, native => native.UseGraphs());
        }

        builder.AddInterceptors(new GraphReferenceTestContexts.ReferenceConnectionGuard());
        var registrations = new ServiceCollection();

        foreach (var extension in builder.Options.Extensions)
        {
            extension.ApplyServices(registrations);
        }

        // WHY: These owned transport-only profiles need no Core replacements. Their actual native
        // services have a test lifetime instead of occupying EF's process-wide provider cache.
        using var services = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder.UseInternalServiceProvider(services);
        using var context = new NativeContext(builder.Options);
        var actual = context.GetService<IRelationalConnection>()
            .DbConnection;

        // Act
        var reference = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        // Assert
        Assert.Equal("GraphReferences", reference.Domain!.StoreAddress.Database);
        Assert.Equal("127.0.0.1", reference.Domain.StoreAddress.Endpoint);
        Assert.Equal(ConnectionState.Closed, actual.State);
        Assert.Same(
            actual,
            context.GetService<IRelationalConnection>()
                .DbConnection);

        if (!dataSource)
        {
            Assert.Same(borrowed, actual);
        }
    }

    [Theory]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;", 3306u)]
    [InlineData("Host=127.0.0.1;Initial Catalog=GraphReferences;Port=3306;", 3306u)]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Port=43127;", 43127u)]
    public void CaptureAddress_NativeConfiguration_ProjectsExactNonsecretAddressFields(
        string connectionString,
        uint port
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(connectionString);
        var provider = new MySqlGraphReferenceProvider();

        // Act
        var address = provider.CaptureAddress(context);

        // Assert
        Assert.Equal(1, address.Format);
        Assert.Equal("Doka.EntityFrameworkCore.MySql", address.Provider);
        Assert.Equal("TCP", address.Transport);
        Assert.Equal("127.0.0.1", address.Endpoint);
        Assert.Equal(port, address.Port);
        Assert.Equal("GraphReferences", address.Database);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [InlineData("Server=one,two;Database=GraphReferences;")]
    [InlineData("Server=/tmp/mysql.sock;Database=GraphReferences;")]
    [InlineData("Server=./mysql.sock;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Protocol=UnixSocket;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Protocol=Pipe;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Preferred;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Required;")]
    [InlineData("Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;")]
    public void CaptureAddress_UnsupportedRoutes_AreRejectedWithoutOpeningAConnection(
        string connectionString
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(connectionString);
        var provider = new MySqlGraphReferenceProvider();

        // Act
        var error = Assert.Throws<GraphQueryException>(() => provider.CaptureAddress(context));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, error.Reason);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [InlineData("Server=localhost;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=graphreferences;")]
    [InlineData("Server=127.0.0.1;Database=Other;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Port=3307;")]
    public void ValidateAddress_AddressComparison_PreservesEndpointDatabaseAndPortDistinctions(
        string other
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        using var changed = GraphReferenceTestContexts.Create(other);
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => provider.ValidateAddress(changed, captured));

        // Assert
        Assert.Contains("address", error.Message, StringComparison.Ordinal);
        Assert.NotEqual(captured, provider.CaptureAddress(changed));
    }

    [Fact]
    public void CaptureAddress_SecretsAndUnrelatedConnectionOptions_DoNotChangeTheReferenceNamespace()
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create();
        using var second = GraphReferenceTestContexts.Create(
            "Server=127.0.0.1;Database=GraphReferences;UserID=another;Password=hidden;Pooling=false;"
            + "Connection Timeout=7;Default Command Timeout=13;");

        var provider = new MySqlGraphReferenceProvider();

        // Act
        var firstAddress = provider.CaptureAddress(first);
        var secondAddress = provider.CaptureAddress(second);

        // Assert
        Assert.Equal(firstAddress, secondAddress);
        Assert.Equal(firstAddress.GetHashCode(), secondAddress.GetHashCode());
        Assert.DoesNotContain("hidden", firstAddress.ToString(), StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            second.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Other")]
    public void ValidateExecutionAddress_RuntimeDatabaseEvidence_MustMatchEvenWhenThePublicConfigurationMatches(
        string? database
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => provider.ValidateExecutionAddress(
            captured,
            context.Database.GetDbConnection(),
            database));

        // Assert
        Assert.Contains("database", error.Message, StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void ValidateExecutionAddress_MatchingExecutionProjection_DoesNotOpenAClosedNativeConnection()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Record.Exception(() => provider.ValidateExecutionAddress(
            captured,

            // WHY: Record.Exception completes this address check before the enclosing context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.Database.GetDbConnection(),
            "GraphReferences"));

        // Assert
        Assert.Null(error);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>A changed immutable configuration on the same native connection cannot reuse an older route.</summary>
    [Theory]
    [InlineData("Server=localhost;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=graphreferences;")]
    [InlineData("Server=127.0.0.1;Database=Other;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Port=3307;")]
    public void CaptureAddress_SameConnectionReconfiguration_InvalidatesTheBoundAddress(
        string configuration
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);
        var native = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());

        // Act
        native.ConnectionString = configuration;
        var changed = provider.CaptureAddress(context);

        // WHY: Record.Exception completes this reconfiguration check before the enclosing context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateAddress(context, captured));

        // Assert
        Assert.NotEqual(captured, changed);
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(ConnectionState.Closed, native.State);
    }

    /// <summary>A previously accepted connection cannot lend its cached projection to unsupported routing.</summary>
    [Theory]
    [InlineData("Server=one,two;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Protocol=UnixSocket;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Preferred;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Required;")]
    public void ValidateAddress_UnsupportedReconfiguration_CannotBorrowAPreviousProjection(
        string configuration
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);
        var native = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());

        // Act
        native.ConnectionString = configuration;

        // WHY: Record.Exception completes this reconfiguration check before the enclosing context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateAddress(context, captured));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(ConnectionState.Closed, native.State);
    }

    /// <summary>
    /// A warm projection still checks the current native database before accepting stale session facts.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ChangeDatabaseAsync_NativeDatabase_ChangeCannotReuseAWarmConfiguredAddress(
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var native = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        await native.ChangeDatabaseAsync("information_schema", cancellationToken);
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, native, captured.Database));

        // Assert
        Assert.Equal(ConnectionState.Open, native.State);
        Assert.Equal("information_schema", native.Database);
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Fact]
    public void ValidateExecutionAddress_OpaqueConnectionDisplayFields_CannotClaimANativeAddressNamespace()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        using var opaque = new OpaqueReferenceConnection();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Assert.Throws<GraphQueryException>(() =>
            provider.ValidateExecutionAddress(captured, opaque, "GraphReferences"));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, error.Reason);
        Assert.Equal(ConnectionState.Closed, opaque.State);
    }

    [Theory]
    [InlineData("wrong-type")]
    [InlineData("wrong-provider")]
    [InlineData("unselected")]
    public void ResolveReferenceProvider_ResolvedNativeReferenceServices_MustMatchBothSelectedTypeAndProvider(
        string kind
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var original = context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>()!;

        var extension = kind switch
        {
            "unselected" => new GraphOptionsExtension(original.ProviderPolicyType),
            "wrong-provider" => new GraphOptionsExtension(
                original.ProviderPolicyType,
                referenceProviderType: typeof(ForeignGraphReferenceProvider)),
            _ => original,
        };

        GraphReferenceProvider[] providers = [new ForeignGraphReferenceProvider()];

        // Act
        var error = Assert.Throws<InvalidOperationException>(() =>
            extension.ResolveReferenceProvider(providers, "Doka.EntityFrameworkCore.MySql"));

        // Assert
        Assert.Contains("provider", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UseMySql_NativeRegistration_RejectsAPreviouslySelectedForeignReferenceService()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var original = context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>()!;

        var builder = new DbContextOptionsBuilder<NativeContext>();
        var foreign = new GraphOptionsExtension(
            original.ProviderPolicyType,
            queryExecutorType: original.QueryExecutorType,
            nativeConventionType: original.NativeConventionType,
            referenceProviderType: typeof(ForeignGraphReferenceProvider));

        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(foreign);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => builder.UseMySql(
            "Server=127.0.0.1;Database=GraphReferences;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs()));

        // Assert
        Assert.Contains("Only one", error.Message, StringComparison.Ordinal);
        Assert.Same(foreign, builder.Options.FindExtension<GraphOptionsExtension>());
    }

    [Fact]
    public void Constructor_OpenGenericProviderType_IsNotAConcreteSingletonImplementation()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var original = context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>()!;

        // Act
        var error = Assert.Throws<ArgumentException>(() => new GraphOptionsExtension(
            original.ProviderPolicyType,
            referenceProviderType: typeof(GenericReferenceProvider<>)));

        // Assert
        Assert.Equal("referenceProviderType", error.ParamName);
    }

    /// <summary>Provides deliberately incompatible native facts to isolate selection validation.</summary>
    private class ForeignGraphReferenceProvider : GraphReferenceProvider
    {
        internal override string ProviderName => "foreign";

        internal override GraphStoreAddress CaptureAddress(
            DbContext context
        ) => throw new NotSupportedException();

        internal override GraphReferenceComparison<TGraphKey> GetGraphReferenceComparison<TGraphKey>(
            GraphModelDescriptor descriptor
        ) => throw new NotSupportedException();

        internal override void ValidateAddress(
            DbContext context,
            GraphStoreAddress captured
        ) => throw new NotSupportedException();

        internal override void ValidateExecutionAddress(
            GraphStoreAddress captured,
            DbConnection actualConnection,
            string? actualDatabase
        ) => throw new NotSupportedException();
    }

    // WHY: The test needs an open generic type to prove that it is rejected.
    // ReSharper disable once UnusedTypeParameter
    private sealed class GenericReferenceProvider<T> : ForeignGraphReferenceProvider;

    /// <summary>Offers plausible display text without the native routing contract.</summary>
    private sealed class OpaqueReferenceConnection : DbConnection
    {
        [AllowNull]
        public override string ConnectionString
        {
            get => "Server=127.0.0.1;Database=GraphReferences;";
            set => throw new NotSupportedException();
        }

        public override string Database => "GraphReferences";
        public override string DataSource => "127.0.0.1";
        public override string ServerVersion => "12.3.3-MariaDB";
        public override ConnectionState State => ConnectionState.Closed;

        public override void ChangeDatabase(
            string databaseName
        ) => throw new NotSupportedException();

        public override void Close() { }

        public override void Open() => throw new InvalidOperationException("Opaque reference attempted IO.");

        protected override DbTransaction BeginDbTransaction(
            IsolationLevel isolationLevel
        ) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }
}

/// <summary>Builds real native models without allowing any network access in reference unit tests.</summary>
internal static class GraphReferenceTestContexts
{
    internal static NativeContext Create(
        string connectionString = "Server=127.0.0.1;Database=GraphReferences;UserID=offline;",
        Action<ModelBuilder>? configure = null
    )
    {
        var builder = new DbContextOptionsBuilder<NativeContext>();
        builder
            .UseMySql(
                connectionString,
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new ReferenceConnectionGuard());

        return new NativeContext(builder.Options)
        {
            Configuration = configure ?? NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = new Version(12, 3, 3),
        };
    }

    internal sealed class ReferenceConnectionGuard : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        ) => throw new InvalidOperationException("Reference construction attempted IO.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("Reference construction attempted IO.");
    }
}
