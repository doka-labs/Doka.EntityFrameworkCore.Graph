namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Observes constant-sensitive native comparison on a genuinely mapped opaque YEAR owner.</summary>
public sealed class GraphPrivateProofInputStageYearTests
{
    private static readonly long[] s_yearInputs = [24L, 0L, 69L, 70L, 1880L, 2160L];
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofInputStageYearTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Uses each selected native server without deriving semantics from its version label.</summary>
    public static TheoryData<string> Targets => GraphPrivateProofSharedCoordinateTests.Targets;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Distinguishes an original once-bound YEAR comparison from a widened integer-column join.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CreateCommand_NativeYearOwnerConstantNormalization_IsNotAGenericIntegerStage(
        string target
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
        var definition = GraphBinding.Create(context, typeof(YearGraph))
            .Descriptor;

        var child = definition.Sources.Single(source => source.Kind is GraphSourceKind.Window);
        var key = GraphSourceScope.OwnerRole(child)
            .KeyBinding!;

        var canonicalType = key.CanonicalType;
        var property = key.Components.Single()
            .Property!.Metadata;

        var scalarType = MySqlGraphIdentityFacts.ScalarTypeNameBase(property.GetRelationalTypeMapping());
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(child.Metadata, helper);
        var stage = helper.DelimitIdentifier("proof_year_input_stage");
        var inputs = s_yearInputs;

        await ExecuteAsync(
            context,
            $$"""INSERT INTO {{table.Address}} (`Id`,`Owner`) VALUES (1,2024),(2,0),(3,2069),(4,1970)""",
            null,
            cancellationToken);

        var created = false;

        try
        {
            await ExecuteAsync(
                context,
                $$"""
                CREATE TEMPORARY TABLE {{stage}} (`Sequence` INT NOT NULL PRIMARY KEY,`Input` BIGINT NOT
                NULL) ENGINE=InnoDB
                """,
                null,
                cancellationToken);

            created = true;
            var boundInputs = new long[inputs.Length];
            List<(long Input, long Direct, string Echo)> actual = [];

            // Act
            // WHY: Compare one complete native/staged batch after collecting all parameter and row observations.
            for (var ordinal = 0; ordinal < inputs.Length; ordinal++)
            {
                await using var binder = context
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                var model = new SimpleEdgeKey<long>(inputs[ordinal], 999L, EdgeKind.Directed);
                var mapping = property.GetRelationalTypeMapping();
                var native =
                    MySqlGraphCommand.BindNativeParameter(
                        binder,
                        new MySqlGraphParameter("input", mapping, model, false)) as MySqlParameter
                    ?? throw new InvalidOperationException("The fixture requires an actual native parameter.");

                var captured = MySqlGraphNativeParameter.CaptureNative(native);
                var recipe = captured.RetainInputValue();
                boundInputs[ordinal] = Convert.ToInt64(native.Value, CultureInfo.InvariantCulture);
                var parameter = new MySqlGraphParameter("input", mapping, recipe, false);
                var direct = await CountAsync(
                    context,
                    $$"""
                    SELECT COUNT(*),CAST(@input AS CHAR)
                    FROM {{table.Address}}
                    WHERE {{table.Column(property)}}=@input
                    """,
                    parameter,
                    cancellationToken);

                await ExecuteAsync(
                    context,
                    $$"""
                    INSERT INTO {{stage}} (`Sequence`,`Input`)
                    VALUES ({{ordinal.ToString(CultureInfo.InvariantCulture)}},@input)
                    """,
                    [parameter],
                    cancellationToken);

                actual.Add((inputs[ordinal], direct.Count, direct.Echo));
            }

            var locator = child.Metadata.FindPrimaryKey()!.Properties.Single();
            var staged = await ReadStagedAsync(
                context,
                $$"""
                SELECT i.`Sequence`,COUNT({{table.Column(locator, "c")}})
                FROM {{stage}} AS i
                LEFT JOIN {{table.Address}} AS c ON {{table.Column(property, "c")}}=i.`Input`
                GROUP BY i.`Sequence`
                ORDER BY i.`Sequence`
                """,
                cancellationToken);

            // Assert
            Assert.Equal(typeof(SimpleEdgeKey<long>), canonicalType);
            Assert.Equal("year", scalarType);
            Assert.Equal(inputs.Length, staged.Count);

            // WHY: Compare each independently captured native/staged ordinal after the complete batch has executed.
            for (var ordinal = 0; ordinal < staged.Count; ordinal++)
            {
                Assert.Equal(ordinal, staged[ordinal].Sequence);
                Assert.Equal(inputs[ordinal], boundInputs[ordinal]);
            }

            _output.WriteLine(
                JsonSerializer.Serialize(
                    actual.Select((row, index) => new
                    {
                        row.Input,
                        row.Direct,
                        Staged = staged[index].Count,
                        row.Echo,
                    })));

            Assert.Equal(24L, actual[0].Input);
            Assert.Equal("24", actual[0].Echo);
            Assert.Equal(1L, actual[0].Direct);
            Assert.Equal(0L, staged[0].Count);
            Assert.All(actual, row => Assert.Equal(row.Input.ToString(CultureInfo.InvariantCulture), row.Echo));
            Assert.Empty(context.ChangeTracker.Entries());
            Assert.Equal(0, database.Probe.OpenReaders);
            Assert.Equal(0, database.Probe.HostConstructions);
            Assert.Equal(0, database.Probe.HostMaterializations);
        }
        finally
        {
            if (created)
            {
                await ExecuteAsync(
                    context,
                    $$"""
                    DROP TEMPORARY TABLE {{stage}}
                    """,
                    null,
                    CancellationToken.None);
            }
        }
    }

    private static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        if (parameters is not null)
        {
            // WHY: Bind each supplied year-input parameter in its original order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                var parameter = parameters[parameterIndex];
                command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, parameter));
            }
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<(long Count, string Echo)> CountAsync(
        NativeContext context,
        string sql,
        MySqlGraphParameter? parameter,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        if (parameter is { } actual)
        {
            command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, actual));
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        Assert.True(await native.ReadAsync(cancellationToken));
        var result = (native.GetInt64(0), native.IsDBNull(1)
            ? string.Empty
            : native.GetString(1));

        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

    private static async Task<List<(int Sequence, long Count)>> ReadStagedAsync(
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
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        List<(int, long)> result = [];

        while (await native.ReadAsync(cancellationToken))
        {
            result.Add((native.GetInt32(0), native.GetInt64(1)));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<YearNode>()
            .ToTable("ProofYearNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<YearNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<YearEdge>()
            .ToTable("ProofYearEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<YearEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<YearWindow>()
            .ToTable("ProofYearWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<YearWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<YearWindow>()
            .Property(row => row.Owner)
            .HasColumnType("year")
            .HasConversion(
                new ValueConverter<SimpleEdgeKey<long>, short>(
                    key => checked((short)key.First),
                    value => new SimpleEdgeKey<long>(value, 777L, EdgeKind.Directed)));

        model.HasGraph<YearGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<YearNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<YearEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Id > 0)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<YearWindow>(window => window
                        .HasEdgeKey(row => row.Owner)
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    /// <summary>Declares an opaque native YEAR child owner.</summary>
    public sealed class YearGraph : GraphAccess<long, long>;

    /// <summary>Supplies canonical parent endpoint values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class YearNode
    {
        /// <summary>Gets or sets the canonical and physical identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Declares the real simple-edge parent of the converted owner.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class YearEdge
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first canonical endpoint.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the second canonical endpoint.</summary>
        public long To { get; set; }
    }

    /// <summary>Maps an intentionally non-injective whole simple key to native YEAR.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class YearWindow
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual opaque owner.</summary>
        public SimpleEdgeKey<long> Owner { get; set; }

        /// <summary>Gets or sets the inclusive availability bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive availability bound.</summary>
        public DateTime? End { get; set; }
    }
}
