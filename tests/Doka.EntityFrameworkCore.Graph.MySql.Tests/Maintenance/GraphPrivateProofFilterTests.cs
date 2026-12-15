namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates complete physical private rows from ordinary Host and source participation filters.</summary>
public sealed class GraphPrivateProofFilterTests
{
    private static readonly string[] s_expectedStringPairedProofOwnersPairedProofStorage =
        ["PairedProofOwners", "PairedProofStorage"];

    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofFilterTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Pairs each native profile with the presence or absence of the private entity filter.</summary>
    public static TheoryData<string, bool> Targets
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

    /// <summary>Sees hidden private rows while retaining both ordinary Host and declared source filters.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ValidateAsync_PrivatePhysicalObservation_PreservesOrdinaryOwnerFilters(
        string target,
        bool hidePrivate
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

        await using var bootstrap = database.CreateContext();
        await bootstrap.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            bootstrap,
            """
            INSERT INTO `PairedProofOwners` (`Id`,`Visible`,`SourceVisible`)
            VALUES (1,1,1),(2,0,1),(3,1,0),(4,1,1)
            """,
            cancellationToken);

        var definition = GraphBinding.Create(bootstrap, typeof(PairedFilterGraph))
            .Descriptor;

        var binding = GraphPrivateProofSchema.Bind(definition, definition.Sources.Single());

        var table = new MySqlGraphMutationTable(binding.Source.Metadata, bootstrap.GetService<ISqlGenerationHelper>());

        foreach (var owner in new[] { 1, 2, 3 })
        {
            await using var command = bootstrap
                .Database
                .GetDbConnection()
                .CreateCommand();

            BindPrivateSeed(command, binding, table, owner);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
        }

        var policy = bootstrap
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var mappings = bootstrap.GetService<ITypeMappingSource>();
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, false, true);
        await using var context = new NativeContext(options.Options)
        {
            Configuration = model =>
            {
                Configure(model);
                GraphModelCompiler.Reconcile((IConventionModel)model.Model, [policy], mappings);
                model
                    .Entity<PairedProofOwner>()
                    .HasQueryFilter(row => row.Visible);

                if (hidePrivate)
                {
                    model
                        .SharedTypeEntity<Dictionary<string, object>>(binding.Source.Metadata.Name)
                        .HasQueryFilter(row => EF.Property<int>(row, "OwnerAddress0") != 1);
                }
            },
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<PairedFilterGraph>()
            .InGraph(7L)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.VersionProofs },
                cancellationToken);

        // Assert
        Assert.Equal(GraphValidationAreas.VersionProofs, report.ValidatedAreas);
        Assert.Equal(3L, report.TotalFindingCount.Value);
        Assert.Equal(3, report.Findings.Count);
        Assert.All(report.Findings, finding => Assert.Equal(GraphValidationCode.VersionProof, finding.Code));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => s_expectedStringPairedProofOwnersPairedProofStorage.Any(name
                => command.Sql.StartsWith($$"""INSERT INTO `{{name}}`""", StringComparison.Ordinal)
                || command.Sql.StartsWith($$"""UPDATE `{{name}}`""", StringComparison.Ordinal)
                || command.Sql.StartsWith($$"""DELETE FROM `{{name}}`""", StringComparison.Ordinal)));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static void BindPrivateSeed(
        DbCommand command,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphMutationTable table,
        int owner
    )
    {
        object?[] values = [7L, owner, Guid.Empty];
        var properties = binding
            .Address
            .Concat(binding.Components)
            .ToArray();

        var parameters = new string[properties.Length];

        for (var index = 0; index < properties.Length; index++)
        {
            var name = "privateSeed" + index.ToString(CultureInfo.InvariantCulture);
            parameters[index] = $$"""@{{name}}""";
            command.Parameters.Add(
                MySqlGraphCommand.BindNativeParameter(
                    command,
                    new MySqlGraphParameter(
                        name,
                        properties[index]
                            .GetRelationalTypeMapping(),
                        values[index],
                        false)));
        }

        command.CommandText = $$"""
            INSERT INTO {{table.Address}} ({{
                string.Join(',', properties.Select(property => table.Column(property)))
            }}) VALUES ({{string.Join(',', parameters)}})
            """;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<PairedProofOwner>()
            .ToTable("PairedProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PairedProofOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<PairedFilterGraph>(graph =>
        {
            graph
                .HasIdentity("paired-private-proof-filters")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<PairedProofOwner>(source => source
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.SourceVisible)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("PairedProofStorage")));
        });
    }

    /// <summary>Declares optional source-private storage independently of a complete Host-read proof.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PairedFilterGraph : GraphAccess<long, int>;

    /// <summary>Offers independent ordinary Host visibility and configured source participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PairedProofOwner : INativeHostEntity
    {
        /// <summary>Records forbidden Host materialization during proof validation.</summary>
        public PairedProofOwner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical and canonical owner identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets ordinary Host visibility.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets declared Graph source participation.</summary>
        public bool SourceVisible { get; set; }
    }
}
