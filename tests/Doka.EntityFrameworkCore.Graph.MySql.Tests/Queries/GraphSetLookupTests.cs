namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native result lookups and lossless reference storage without timing thresholds.</summary>
public sealed partial class GraphSetLookupTests
{
    private static readonly bool[] s_expectedBoolTrueTrueFalseFalse = [true, true, false, false];
    private static readonly string[] s_expectedStringAb = ["A", "B"];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The selected native database fixture.</param>
    public GraphSetLookupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets complete scalar, Guid, composite and wide-key domains for both storage modes.</summary>
    public static TheoryData<string, string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var domain in new[]
                    {
                        "long",
                        "guid",
                        "composite",
                        "wide",
                        "unbounded",
                    })
                {
                    cases.Add(target.Alias, domain, false);
                    cases.Add(target.Alias, domain, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independent corruptions of the installed result lookup inventory.</summary>
    public static TheoryData<string, string> DriftCases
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
                foreach (var drift in new[]
                    {
                        "missing",
                        "prefix",
                        "unique",
                        "hidden",
                        "extra",
                    })
                {
                    cases.Add(target.Alias, drift);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets native targets for the ordinary producer's actual per-role lookup purposes.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    private static void Configure(
        ModelBuilder model,
        string domain,
        bool installed
    )
    {
        if (domain == "long")
        {
            NativeGraphDefinitions.ConfigureScalar(model);

            if (installed)
            {
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("Lookup"));
            }
        }
        else if (domain == "guid")
        {
            NativeGraphDefinitions.ConfigureJoined(model);

            if (installed)
            {
                model.HasGraph<NativeJoinedGraph>(graph => graph.UseInstalledWorksets("Lookup"));
            }
        }
        else if (domain == "composite")
        {
            NativeGraphDefinitions.ConfigureComposite(model);

            if (installed)
            {
                model.HasGraph<NativeCompositeGraph>(graph => graph.UseInstalledWorksets("Lookup"));
            }
        }
        else
        {
            model
                .Entity<GraphTemporaryWorksetTests.WorkspaceNode>()
                .ToTable("LookupWideNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<GraphTemporaryWorksetTests.WorkspaceNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<GraphTemporaryWorksetTests.WorkspaceNode>()
                .Property(row => row.Id)
                .IsRequired()
                .HasColumnType(
                    domain == "wide"
                        ? "varchar(760)"
                        : "longtext")
                .UseCollation("utf8mb4_bin");

            model.HasGraph<GraphTemporaryWorksetTests.WorkspaceGraph>(graph =>
            {
                graph
                    .HasIdentity("lookup.wide")
                    .IsDirected()
                    .IsMultigraph()
                    .FixedInstance(7L);

                graph.Nodes<GraphTemporaryWorksetTests.WorkspaceNode>(node => node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.StorageId > 0));

                if (installed)
                {
                    graph.UseInstalledWorksets("Lookup");
                }
            });
        }
    }

    private static object?[][] Values(
        string domain
    ) => domain switch
    {
        "long" => Enumerable
            .Range(1, 128)
            .Select(index => new object?[] { (long)index })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        "guid" => Enumerable
            .Range(1, 128)
            .Select(index => new object?[]
            {
                Guid.Parse("11111111-1111-1111-1111-" + index.ToString("D12", CultureInfo.InvariantCulture)),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        "composite" => Enumerable
            .Range(1, 128)
            .Select(index => new object?[] { 1, "node" + index.ToString(CultureInfo.InvariantCulture) })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        _ => s_expectedStringAb
            .Select(suffix => new object?[]
            {
                new string(
                    'x',
                    domain == "wide"
                        ? 759
                        : 1500)
                + suffix,
                new string(
                    'y',
                    domain == "wide"
                        ? 759
                        : 1500)
                + suffix,
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
    };

    /// <summary>Reads native metadata or plans on the test's existing connection and transaction.</summary>
    internal static async Task<List<Dictionary<string, object?>>> RowsAsync(
        NativeContext context,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        // WHY: Bind the supplied lookup parameters in their declared order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
        {
            var parameter = parameters[parameterIndex];
            command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, parameter));
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        List<Dictionary<string, object?>> rows = [];

        while (await native.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);

            for (var index = 0; index < native.FieldCount; index++)
            {
                row.Add(
                    native.GetName(index),
                    native.IsDBNull(index)
                        ? null
                        : native.GetValue(index));
            }

            rows.Add(row);
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return rows;
    }
}
