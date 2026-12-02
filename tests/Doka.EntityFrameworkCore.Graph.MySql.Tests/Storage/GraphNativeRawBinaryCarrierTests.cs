using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks original native binary bytes separately from typed or model getter behavior.</summary>
/// <remarks>Standalone readers establish raw behavior, never same-session Graph page or input authority.</remarks>
public sealed partial class GraphNativeRawBinaryCarrierTests
{
    private static readonly Lazy<object> s_loadedConnector = new(ReadConnector);
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeRawBinaryCarrierTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses all approved binary GUID formats, both exact native kinds and each row premise.</summary>
    public static TheoryData<string, MySqlGuidFormat, string, string> BinaryCases
    {
        get
        {
            var cases = new TheoryData<string, MySqlGuidFormat, string, string>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var format in new[]
                    {
                        MySqlGuidFormat.Binary16,
                        MySqlGuidFormat.TimeSwapBinary16,
                        MySqlGuidFormat.LittleEndianBinary16,
                    })
                {
                    foreach (var kind in new[] { "binary", "varbinary" })
                    {
                        foreach (var rows in new[] { "value", "zero", "empty", "null" })
                        {
                            cases.Add(target.Alias, format, kind, rows);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises source, frame, disposal and native-kind boundaries for each binary driver format.</summary>
    public static TheoryData<string, MySqlGuidFormat, string> WitnessCases
    {
        get
        {
            var cases = new TheoryData<string, MySqlGuidFormat, string>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var format in new[]
                    {
                        MySqlGuidFormat.Binary16,
                        MySqlGuidFormat.TimeSwapBinary16,
                        MySqlGuidFormat.LittleEndianBinary16,
                    })
                {
                    foreach (var mode in new[] { "source", "frame", "disposed", "kind" })
                    {
                        cases.Add(target.Alias, format, mode);
                    }
                }
            }

            return cases;
        }
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        MySqlGraphPhysicalSource.Range range,
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts
            .ReadProtectedAsync(
                frame,
                observation,
                binding,
                source,
                range.RequireLocator(frame, source.Metadata),
                [property],
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static MySqlGraphDirectQuery.Origin Origin(
        GraphSourceDescriptor source,
        IProperty property
    )
    {
        var table = StoreObjectIdentifier.Table(source.Metadata.GetTableName()!, source.Metadata.GetSchema());

        return new MySqlGraphDirectQuery.Origin(
            property,
            table,
            property.GetColumnName(table)!,
            "Raw0",
            0,
            MySqlGraphDirectQuery.Carrier.Native,
            typeof(byte[]),
            MySqlGraphNativeScalarMapping.Create(
                property,
                typeof(byte[])),
            property.IsColumnNullable(table));
    }

    private static object ReadConnector()
    {
        var assembly = typeof(MySqlConnection).Assembly;
        var location = Path.GetFullPath(assembly.Location);
        using var input = File.OpenRead(location);

        return new
        {
            location,
            sha256 = Convert.ToHexStringLower(SHA256.HashData(input)),
            mvid = assembly.ManifestModule.ModuleVersionId,
            name = assembly.GetName()
                .Name,
            version = assembly
                .GetName()
                .Version
                ?.ToString(),
            process = Environment.ProcessId,
        };
    }

    private static MySqlConnection CreateConnection(
        NativeContext context,
        MySqlGuidFormat format
    )
    {
        var connectionString = context.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The native binary fixture has no configured connection.");

        var connection = new MySqlConnectionStringBuilder(connectionString)
        {
            GuidFormat = format,
        };

        return new MySqlConnection(connection.ConnectionString);
    }

    private static byte[]? Expected(
        string kind,
        string rows
    ) => rows switch
    {
        "value" => Convert.FromHexString("00112233445566778899AABBCCDDEEFF"),
        "zero" => kind is "binary"
            ? new byte[16]
            : [],
        _ => null,
    };

    private static async Task SeedAsync(
        NativeDatabase database,
        string rows,
        CancellationToken cancellationToken
    )
    {
        if (rows is "empty")
        {
            return;
        }

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "INSERT INTO `RawBinaryRows` (`Id`, `Kind`, `Bytes`) VALUES (1, 'B', @bytes)";
        var value = command.CreateParameter();
        value.ParameterName = "@bytes";
        value.DbType = DbType.Binary;
        value.Value = rows switch
        {
            "null" => DBNull.Value,
            _ => rows switch
            {
                "zero" => [],
                _ => Convert.FromHexString("00112233445566778899AABBCCDDEEFF"),
            },
        };

        command.Parameters.Add(value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model,
        string kind
    )
    {
        var root = model.Entity<BinaryBase>();
        root
            .ToTable("RawBinaryRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        root
            .Property(row => row.Id)
            .ValueGeneratedNever();

        root
            .HasDiscriminator<string>("Kind")
            .HasValue<BinaryRow>("B")
            .HasValue<OtherRow>("O");

        root
            .Property<string>("Kind")
            .HasMaxLength(1);

        model
            .Entity<BinaryRow>()
            .Property(row => row.Bytes)
            .HasMaxLength(16)
            .HasColumnType($$"""{{kind}}(16)""")
            .IsRequired();

        model
            .Entity<ForeignRow>()
            .ToTable("ForeignBinaryRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ForeignRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ForeignRow>()
            .Property(row => row.Bytes)
            .HasMaxLength(16)
            .HasColumnType($$"""{{kind}}(16)""")
            .IsRequired();

        model
            .Entity<TextRow>()
            .ToTable("TextBinaryControl")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<TextRow>()
            .Property(row => row.Text)
            .HasColumnType("char(36)")
            .HasMaxLength(36)
            .IsRequired();

        model.HasGraph<BinaryGraph>(graph =>
        {
            graph
                .HasIdentity("raw.binary.carrier")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<BinaryRow>(source => source.HasNodeKey(row => row.Bytes));
            graph.HostNodes<ForeignRow>(source => source.HasNodeKey(row => row.Bytes));
        });

        model.HasGraph<TextGraph>(graph =>
        {
            graph
                .HasIdentity("raw.binary.text-control")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<TextRow>(source => source.HasNodeKey(row => row.Text));
        });
    }

    /// <summary>Declares actual binary origins without a Host typed-getter claim.</summary>
    public sealed class BinaryGraph : GraphAccess<long, byte[]>;

    /// <summary>Declares the genuine textual UUID negative control.</summary>
    public sealed class TextGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private abstract class BinaryBase : INativeHostEntity
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BinaryRow : BinaryBase
    {
        public byte[] Bytes { get; set; } = [];
    }

    private sealed class OtherRow : BinaryBase;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ForeignRow : INativeHostEntity
    {
        public long Id { get; set; }
        public byte[] Bytes { get; set; } = [];
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TextRow : INativeHostEntity
    {
        public long Id { get; set; }
        public string Text { get; set; } = string.Empty;
    }
}
