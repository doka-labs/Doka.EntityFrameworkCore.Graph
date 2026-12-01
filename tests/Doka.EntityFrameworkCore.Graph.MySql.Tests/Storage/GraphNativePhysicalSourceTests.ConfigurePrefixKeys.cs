namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private static void ConfigurePrefixKeys(
        ModelBuilder model,
        PrefixCodec codec
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var converter = new ValueConverter<PrefixKey, long>(
            value => codec.Encode(value),
            value => new PrefixKey(value));

        model
            .Entity<PrefixInstance>()
            .ToTable("PrefixGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PrefixInstance>()
            .Property(row => row.Id)
            .HasConversion(converter)
            .ValueGeneratedNever();

        model
            .Entity<PrefixNode>()
            .ToTable("PrefixNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PrefixNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<PrefixNode>()
            .Property(row => row.Scope)
            .HasConversion(converter);

        model
            .Entity<PrefixNode>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .Entity<PrefixEdge>()
            .ToTable("PrefixEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PrefixEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<PrefixEdge>()
            .Property(row => row.Scope)
            .HasConversion(converter);

        model.HasGraph<PrefixGraph>(graph =>
        {
            graph
                .HasIdentity("physical.prefix")
                .IsDirected();

            graph.Instances<PrefixInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<PrefixNode>(source => source
                .HasGraphKey(row => row.Scope)
                .HasNodeKey(row => row.Id));

            graph.Edges<PrefixEdge>(source => source
                .HasGraphKey(row => row.Scope)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    private static void ConfigureCharacterKeys(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<CharacterPhysicalRow>();
        row
            .ToTable("PhysicalCharacterRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Id)
            .HasColumnType("char(1)")
            .HasMaxLength(1)
            .UseCollation("utf8mb4_bin");

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static void ConfigureTinyKeys(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<TinyPhysicalRow>();
        row
            .ToTable("PhysicalTinyRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Id)
            .HasColumnType("tinyint(1)")
            .ValueGeneratedNever();

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static void ConfigureConvertedKeys(
        ModelBuilder model,
        ConvertedKeyCodec codec
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<ConvertedPhysicalRow>();
        row
            .ToTable("PhysicalConvertedRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Id)
            .HasConversion(
                new ValueConverter<ConvertedPhysicalKey, long>(
                    value => codec.Encode(value),
                    value => codec.Decode(value)))
            .ValueGeneratedNever();

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static object?[] Point(
        string scope,
        byte token,
        int id
    ) => [scope, 1, new[] { token }, new Guid(id, 0, 0, new byte[8])];

    private static bool IsPoint(
        string sql
    ) => IsPhysical(sql)
        && sql.Contains("__doka_matches", StringComparison.Ordinal);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PhysicalRow : INativeHostEntity
    {
        public PhysicalRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public string Scope { get; set; } = string.Empty;
        public int Ordinal { get; set; }
        public byte[] Token { get; set; } = [];
        public Guid Id { get; set; }
        public NativeCode Code { get; set; }
        public string Kind { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private abstract class LeafRow : INativeHostEntity
    {
        public string Scope { get; set; } = string.Empty;
        public int Ordinal { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SelectedLeaf : LeafRow
    {
        public string Required { get; set; } = string.Empty;
    }

    private sealed class OtherLeaf : LeafRow;

    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref _timestamp);
        internal void Advance() => Interlocked.Add(ref _timestamp, TimeSpan.TicksPerSecond);
    }

    private sealed class CodeFault
    {
        private readonly Exception _failure;

        public CodeFault(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal bool Armed { get; set; }

        internal NativeCode Decode(
            string value
        ) => Armed
            ? throw _failure
            : new NativeCode(value);
    }

    private readonly record struct PrefixKey(long Value);

    private sealed class PrefixGraph : GraphAccess<PrefixKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixInstance
    {
        public PrefixKey Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixNode
    {
        public long StorageId { get; set; }
        public PrefixKey Scope { get; set; }
        public long Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixEdge
    {
        public long StorageId { get; set; }
        public PrefixKey Scope { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }

    private sealed class PrefixCodec
    {
        internal int Encoded { get; private set; }

        internal long Encode(
            PrefixKey value
        )
        {
            Encoded++;

            return value.Value
                + (Encoded == 1
                    ? 0
                    : 1);
        }

        internal void Reset() => Encoded = 0;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CharacterPhysicalRow : INativeHostEntity
    {
        public string Scope { get; set; } = string.Empty;
        public char Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TinyPhysicalRow : INativeHostEntity
    {
        public string Scope { get; set; } = string.Empty;
        public bool Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private readonly record struct ConvertedPhysicalKey(long Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConvertedPhysicalRow : INativeHostEntity
    {
        public ConvertedPhysicalRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public string Scope { get; set; } = string.Empty;
        public ConvertedPhysicalKey Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private sealed class ConvertedKeyCodec
    {
        private readonly bool _lossyDecoder;

        public ConvertedKeyCodec(
            bool lossyDecoder
        )
        {
            _lossyDecoder = lossyDecoder;
        }

        internal int Encoded { get; private set; }
        internal int Decoded { get; private set; }

        internal long Encode(
            ConvertedPhysicalKey value
        )
        {
            Encoded++;

            return value.Value;
        }

        internal ConvertedPhysicalKey Decode(
            long value
        )
        {
            Decoded++;

            return new ConvertedPhysicalKey(
                _lossyDecoder
                    ? value / 10
                    : value);
        }

        internal void Reset()
        {
            Encoded = 0;
            Decoded = 0;
        }
    }

    private sealed class PointCallerMutation : DbCommandInterceptor
    {
        private readonly object?[] _values;

        public PointCallerMutation(
            object?[] values
        )
        {
            _values = values;
        }

        internal bool Armed { get; set; }
        internal int Calls { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed)
            {
                Armed = false;
                Calls++;
                _values[0] = "other";
                ((byte[])_values[2]!)[0] = 255;
            }

            return ValueTask.FromResult(result);
        }
    }
}
