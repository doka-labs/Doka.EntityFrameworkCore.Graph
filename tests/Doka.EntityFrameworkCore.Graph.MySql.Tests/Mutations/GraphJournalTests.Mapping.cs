namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    private const string Identity = "test.journal.membership";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreferChangeJournal_EligibleGraph_ExposesMigrationOwnershipWithoutOpeningConnection(
        bool mariaDb
    )
    {
        // Arrange
        using var context = new NativeContext(MappingOptions(mariaDb))
        {
            Configuration = static model =>
            {
                Configure(model);
                model.HasGraph<Membership>(graph => graph
                    .PreferChangeJournal()
                    .PreferChangeJournal());
            },
        };

        // Act
        var writer = context
            .Graph<Membership>()
            .InGraph("graph")
            .Structural()
            .Mutations();

        var mapped = writer.HasMappedChangeJournal;

        // Assert
        Assert.True(mapped);
        Assert.Equal(IsolationLevel.RepeatableRead, writer.RequiredIsolation);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void PreferChangeJournal_FilteredSource_UsesExactComparison()
    {
        // Arrange
        using var context = new NativeContext(MappingOptions())
        {
            Configuration = static model =>
            {
                Configure(model);
                model.HasGraph<Membership>(graph => graph.PreferChangeJournal());
                model
                    .Entity<Member>()
                    .HasQueryFilter(row => row.Id != "hidden");
            },
        };

        // Act
        var mapped = context
            .Graph<Membership>()
            .InGraph("graph")
            .Mutations()
            .HasMappedChangeJournal;

        // Assert
        Assert.False(mapped);
        Assert.Null(MySqlGraphJournalDefinition.Resolve(context, Identity));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreferChangeJournal_ExplicitMariaDbRequirementOnMySql_AlwaysRejects(
        bool strictFirst
    )
    {
        // Arrange
        using var context = new NativeContext(MappingOptions(mariaDb: false))
        {
            Configuration = model =>
            {
                Configure(model);
                model.HasGraph<Membership>(graph =>
                {
                    if (strictFirst)
                    {
                        graph
                            .UseMariaDbChangeJournal()
                            .PreferChangeJournal();
                    }
                    else
                    {
                        graph
                            .PreferChangeJournal()
                            .UseMariaDbChangeJournal();
                    }
                });
            },
        };

        // Act
        // WHY: Model construction completes synchronously within this context lease.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    [Fact]
    public void Resolve_RepeatedOptIn_ReusesPhysicalMappingAcrossContexts()
    {
        // Arrange
        var options = MappingOptions();
        using var first = new NativeContext(options) { Configuration = ConfigureAutomatic };
        using var second = new NativeContext(options) { Configuration = ConfigureAutomatic };

        // Act
        var mapping = MySqlGraphJournalDefinition.Resolve(first, Identity);
        var repeated = MySqlGraphJournalDefinition.Resolve(second, Identity);

        // Assert
        Assert.NotNull(mapping);
        Assert.Same(mapping, repeated);
        Assert.Equal(s_definition.Serialize(), mapping.Serialize());
        Assert.Equal(
            ConnectionState.Closed,
            first.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void Resolve_DifferentGraphIdentity_DoesNotInheritAnotherOwnersJournal()
    {
        // Arrange
        using var context = new NativeContext(MappingOptions()) { Configuration = ConfigureAutomatic };

        // Act
        var mapping = MySqlGraphJournalDefinition.Resolve(context, "different.graph");

        // Assert
        Assert.Null(mapping);
    }

    [Fact]
    public void Resolve_ConflictingManualDefinition_RejectsAmbiguousOwnership()
    {
        // Arrange
        using var context = new NativeContext(MappingOptions()) { Configuration = ConfigureAutomatic };
        context.EnableGraphJournal(
            new MySqlGraphJournalDefinition(
                "Inventory",
                "Id",
                "Member",
                "Inventory",
                "Id",
                "Other",
                "Inventory",
                "Source",
                "Target"));

        // Act
        // WHY: The synchronous check completes while the context lease is still valid.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => MySqlGraphJournalDefinition.Resolve(context, Identity));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.SchemaConflict,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    [Fact]
    public void UseMariaDbChangeJournal_FilteredSource_RejectsUnprovableMembership()
    {
        // Arrange
        using var context = new NativeContext(MappingOptions())
        {
            Configuration = static model =>
            {
                ConfigureAutomatic(model);
                model
                    .Entity<Member>()
                    .HasQueryFilter(row => row.Id != "hidden");
            },
        };

        // Act
        // WHY: Model construction is synchronous and cannot outlive this scope.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    [Fact]
    public void UseMariaDbChangeJournal_WrongPrimaryKeyOrder_RejectsBeforeDdl()
    {
        // Arrange
        using var context = new NativeContext(MappingOptions())
        {
            Configuration = static model =>
            {
                ConfigureAutomatic(model);
                model
                    .Entity<Link>()
                    .HasKey(row => new
                    {
                        row.Inventory,
                        row.Target,
                        row.Source,
                    });
            },
        };

        // Act
        // WHY: Model construction is synchronous and cannot outlive this scope.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    [Fact]
    public void Parse_UnknownJournalRevision_RejectsRatherThanReplayingCurrentDdl()
    {
        // Arrange
        const string snapshot = "v999:Inventory|Id|Member|Inventory|Id|Link|Inventory|Source|Target";

        // Act
        var failure = Record.Exception(() => MySqlGraphJournalDefinition.Parse(snapshot));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    [Fact]
    public void Resolve_EquivalentManualActivation_ReusesSnapshotWithoutReplacingModelDefinition()
    {
        // Arrange
        using var context = new NativeContext(MappingOptions()) { Configuration = ConfigureAutomatic };
        var modelDefinition = MySqlGraphJournalDefinition.Resolve(context, Identity);
        var snapshot = s_definition.Serialize();
        context.EnableGraphJournal(s_definition);

        // Act
        var resolved = MySqlGraphJournalDefinition.Resolve(context, Identity);

        // Assert
        Assert.NotNull(resolved);
        Assert.Same(modelDefinition, resolved);
        Assert.Same(snapshot, s_definition.Serialize());
        Assert.StartsWith("v2:", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_IncompleteJournalSnapshot_RejectsMissingCoordinate()
    {
        // Arrange
        const string snapshot = "Inventory|Id|Member|Inventory|Id|Link|Inventory|Source";

        // Act
        var failure = Record.Exception(() => MySqlGraphJournalDefinition.Parse(snapshot));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    private static DbContextOptions<NativeContext> MappingOptions(
        bool mariaDb = true
    ) => new DbContextOptionsBuilder<NativeContext>()
        .UseMySql(
            "Server=127.0.0.1;Database=JournalModel;",
            mariaDb
                ? MySqlServerVersion.MariaDb(new Version(12, 3, 4))
                : MySqlServerVersion.MySql(new Version(8, 4, 0)),
            native => native.UseGraphs())
        .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
        .AddInterceptors(new OfflineConnectionGuard())
        .Options;

    private static void ConfigureAutomatic(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<Membership>(graph => graph
            .UseMariaDbChangeJournal()
            .UseMariaDbChangeJournal());
    }
}
