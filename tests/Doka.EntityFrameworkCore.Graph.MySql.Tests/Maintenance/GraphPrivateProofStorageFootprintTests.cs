namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks bounded metadata dispatch after the actual complete constraint inventory witness.</summary>
public sealed class GraphPrivateProofStorageFootprintTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofStorageFootprintTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Pairs real profiles with empty detail inventories and genuine schema drift.</summary>
    public static TheoryData<string, string> Cases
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
                foreach (var shape in new[] { "empty", "unexpected-check", "unexpected-fk", "missing-column" })
                {
                    result.Add(target.Alias, shape);
                }
            }

            return result;
        }
    }

    /// <summary>Skips only already witnessed empty details and reuses exact requested-column completeness.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task AcquireAsync_CompleteInventory_AvoidsEmptyDetailsAndDuplicateColumnDiscovery(
        string target,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(EmptyPrivateGraph));
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, null);
        Assert.Empty(binding.Source.Metadata.GetForeignKeys());
        Assert.Empty(
            definition.Descriptor.StorageChecks.Single(check => check.EntityName == binding.Source.Metadata.Name)
                .Sql);

        var graph = binding.Address.Single();
        var alteration = UnexpectedShapeSql(shape, binding, context.GetService<ISqlGenerationHelper>());

        if (alteration is not null)
        {
            await MaintenanceFixture.ExecuteAsync(context, alteration, cancellationToken);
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

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                binding.Source.Metadata,
                new Dictionary<IProperty, object?> { [graph] = 7L },
                cancellationToken);

            using var columns = await MySqlGraphPrivateProofStorage.RequireAsync(
                frame,
                definition,
                binding,
                range,
                cancellationToken);

            if (shape is "empty")
            {
                await frame.CompleteAsync(cancellationToken);
            }
        });

        // Assert
        if (shape is "empty")
        {
            Assert.Null(failure);
            AssertCompleteInventoryCommands(database.Probe.Commands);
        }
        else
        {
            var unavailable = Assert.IsType<GraphQueryException>(failure);
            Assert.True(
                unavailable.Reason is GraphQueryFailureReason.UnsupportedCombination
                    or GraphQueryFailureReason.QualificationUndetermined,
                unavailable.ToString());
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static string? UnexpectedShapeSql(
        string shape,
        GraphPrivateProofSchema.Binding binding,
        ISqlGenerationHelper helper
    )
    {
        var store = StoreObjectIdentifier.Table(
            binding.Source.Metadata.GetTableName()!,
            binding.Source.Metadata.GetSchema());

        var table = helper.DelimitIdentifier(store.Name, store.Schema);
        var column = helper.DelimitIdentifier(
            binding
                .Address
                .Single()
                .GetColumnName(store)!);

        if (shape is "missing-column")
        {
            var version = binding.Components.Single(property => property.Name == "PrivateVersion");
            var versionColumn = helper.DelimitIdentifier(version.GetColumnName(store)!);

            return $$"""ALTER TABLE {{table}} DROP COLUMN {{versionColumn}}""";
        }

        return shape switch
        {
            "unexpected-check" =>
                $$"""ALTER TABLE {{table}} ADD CONSTRAINT `UnexpectedPrivateCheck` CHECK ({{column}}>=0)""",
            "unexpected-fk" => $$"""
                ALTER TABLE {{table}} ADD CONSTRAINT `UnexpectedPrivateOwner` FOREIGN KEY ({{column}})
                REFERENCES `EmptyScopeOwners` (`Id`)
                """,
            _ => null,
        };
    }

    private static void AssertCompleteInventoryCommands(
        IReadOnlyList<NativeCommandObservation> commands
    )
    {
        Assert.Single(
            commands,
            command => command.Sql.Contains("information_schema.TABLE_CONSTRAINTS", StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("information_schema.REFERENTIAL_CONSTRAINTS", StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("information_schema.CHECK_CONSTRAINTS", StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith(
                "SELECT COLUMN_NAME FROM information_schema.COLUMNS",
                StringComparison.Ordinal));

        Assert.Contains(
            commands,
            command => command.Sql.StartsWith("SELECT r.positionId, c.COLUMN_TYPE", StringComparison.Ordinal));
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<EmptyOwner>()
            .ToTable("EmptyScopeOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<EmptyOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<EmptyPrivateGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("EmptyScopePrivateProofs"));

            graph.HostNodes<EmptyOwner>(node => node.HasNodeKey(row => row.Id));
        });
    }

    /// <summary>Declares only fixed global private storage.</summary>
    public sealed class EmptyPrivateGraph : GraphAccess<long, long>;

    /// <summary>Supplies the required ordinary graph source without declaring an instance owner.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class EmptyOwner : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction during metadata observation.</summary>
        public EmptyOwner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the genuine mapped physical and canonical owner identity.</summary>
        public long Id { get; set; }
    }
}
