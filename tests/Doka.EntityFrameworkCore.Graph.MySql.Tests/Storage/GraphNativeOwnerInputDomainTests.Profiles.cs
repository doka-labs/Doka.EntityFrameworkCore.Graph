namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeOwnerInputDomainTests
{
    /// <summary>Includes proven wide carriers and actual constant-sensitive or unproved native contexts.</summary>
    public static TheoryData<string, string> Profiles => Cases(
    [
        "text", "binary", "decimal", "integer", "unsigned",
        "tiny", "year", "float", "null",
    ]);

    /// <summary>Uses original native metadata through adversarial Host callbacks and owned cleanup.</summary>
    public static TheoryData<string, string> Faults => Cases(
    [
        "wrapped", "suppressed", "rewrite", "cancel",
        "dispose-input", "dispose-columns", "cleanup",
    ]);

    /// <summary>Revokes forward use through actual foreign or completed lifetimes.</summary>
    public static TheoryData<string, string> Lifetimes => Cases(
    [
        "frame", "binding", "input", "columns",
        "workspace", "domain", "rollback",
    ]);

    /// <summary>Uses the selected original native profiles.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    private static TheoryData<string, string> Cases(
        string[] modes
    )
    {
        var cases = new TheoryData<string, string>();
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

    private static GraphSourceDescriptor Source(
        GraphBinding binding
    ) => binding.Descriptor.Sources
        .Single(source => source.Metadata.ClrType == typeof(InputWindow));

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        IProperty property,
        MySqlGraphPhysicalSource.Range range,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
            frame,
            observation,
            binding,
            source,
            range.RequireLocator(frame, source.Metadata),
            [property],
            cancellationToken);
    }

    private static async Task<long> CountAsync(
        NativeContext context,
        string sql,
        MySqlGraphParameter? parameter,
        CancellationToken cancellationToken
    )
    {
        var connection = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        await using var command = connection.CreateCommand();
        command.Transaction = Assert.IsType<MySqlTransaction>(context.Database.CurrentTransaction!.GetDbTransaction());
        command.CommandText = sql;
        if (parameter is { } input)
        {
            command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, input));
        }

        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.True(await native.ReadAsync(cancellationToken));
        var count = native.GetInt64(0);
        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));

        return count;
    }

    private static object Seed(
        string profile
    ) => profile switch
    {
        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        "binary" => new byte[] { 65, 0, 66 },
        "decimal" => 1.12m,
        "integer" => 2L,
        "unsigned" => 2UL,
        "tiny" => 2,
        "year" => 2024,
        "float" => 0.1f,
        _ => "ALPHA",
    };

    private static void Configure(
        ModelBuilder model,
        string profile
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<InputNode>()
            .ToTable("DomainInputNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InputEdge>()
            .ToTable("DomainInputEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InputWindow>()
            .ToTable("DomainInputWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var property = model
            .Entity<InputWindow>()
            .Property(row => row.Owner);

        if (profile == "binary")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, byte[]>(
                        value => EncodeBytes(value),
                        value => Decode()))
                .HasMaxLength(96);
        }
        else if (profile == "decimal")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, decimal>(
                        value => EncodeDecimal(value),
                        value => Decode()))
                .HasColumnType("decimal(10,2)");
        }
        else if (profile == "integer")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, long>(
                        value => EncodeInteger(value),
                        value => Decode()))
                .HasColumnType("bigint");
        }
        else if (profile == "unsigned")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, ulong>(
                        value => EncodeUnsigned(value),
                        value => Decode()))
                .HasColumnType("bigint unsigned");
        }
        else if (profile == "tiny")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, bool>(
                        value => EncodeBoolean(value),
                        value => Decode()))
                .HasColumnType("tinyint(1)");
        }
        else if (profile == "year")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, short>(
                        value => EncodeYear(value),
                        value => Decode()))
                .HasColumnType("year");
        }
        else if (profile == "float")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, float>(
                        value => EncodeFloat(value),
                        value => Decode()))
                .HasColumnType("float");
        }
        else if (profile == "null")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, string?>(
                        value => EncodeNull(value),
                        value => Decode()))
                .HasMaxLength(96);
        }
        else
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, string>(
                        value => EncodeText(value),
                        value => Decode()))
                .HasMaxLength(96);
        }

        model.HasGraph<InputDomainGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.HostNodes<InputNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<InputEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<InputWindow>(window => window
                        .HasEdgeKey(row => row.Owner)
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static void Encoded()
    {
        if (s_calls.Value is { } calls)
        {
            calls.Count++;
        }
    }

    private static string EncodeText(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First == 1
            ? "Alpha"
            : "alpha";
    }

    private static byte[] EncodeBytes(

        // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
        // ReSharper disable once UnusedParameter.Local
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        return [65, 0, 66];
    }

    private static decimal EncodeDecimal(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First == 1
            ? 1.123m
            : 1.12m;
    }

    private static long EncodeInteger(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First;
    }

    private static ulong EncodeUnsigned(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First == 1
            ? ulong.MaxValue
            : 2UL;
    }

    private static bool EncodeBoolean(

        // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
        // ReSharper disable once UnusedParameter.Local
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return true;
    }

    private static short EncodeYear(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return checked((short)value.First);
    }

    private static float EncodeFloat(

        // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
        // ReSharper disable once UnusedParameter.Local
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return 0.1f;
    }

    private static string? EncodeNull(

        // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
        // ReSharper disable once UnusedParameter.Local
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return null;
    }

    private static SimpleEdgeKey<long> Decode() => new(1, 2, EdgeKind.Undirected);

    private sealed class EncodingCalls
    {
        internal int Count { get; set; }
    }

    /// <summary>Declares a real whole-key child owner with the actual mapped native scalar profile.</summary>
    public sealed class InputDomainGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputNode : INativeHostEntity
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputEdge : INativeHostEntity
    {
        public long Id { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputWindow : INativeHostEntity
    {
        public long Id { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    private sealed class ForgedReader : ForwardingDbDataReader
    {
        private readonly Exception? _cleanup;

        public ForgedReader(
            DbDataReader inner,
            Exception? cleanup
        )
            : base(inner)
        {
            _cleanup = cleanup;
        }

        public override string GetString(
            int ordinal
        ) => "Host fabricated dictionary metadata";

        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();
            if (_cleanup is not null)
            {
                throw _cleanup;
            }
        }
    }
}
