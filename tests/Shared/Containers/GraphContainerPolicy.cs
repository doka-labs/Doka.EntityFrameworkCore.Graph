// WHY: Type aliases keep linked bindings intact when cleanup runs with another consumer's global imports.

using ContainerHostConfig = Docker.DotNet.Models.HostConfig;
using ContainerLabels = System.Collections.Generic.Dictionary<string, string>;
using ContainerParameters = Docker.DotNet.Models.CreateContainerParameters;
using ContainerUlimit = Docker.DotNet.Models.Ulimit;
using ContainerUlimits = System.Collections.Generic.List<Docker.DotNet.Models.Ulimit>;
using DockerAuthentication = DotNet.Testcontainers.Configurations.IDockerEndpointAuthenticationConfiguration;
using NativeContainerSettings = DotNet.Testcontainers.Configurations.TestcontainersSettings;
using ServerSettingValues = System.Collections.Generic.IReadOnlyList<long>;

namespace Doka.Graph.Testing.Containers;

/// <summary>Defines the owned nonshipping servers' bounded resources and explicit dependency boundaries.</summary>
internal static class GraphContainerPolicy
{
    internal const long NativeMemoryBytes = 2L * 1024 * 1024 * 1024;
    internal const long PostgresMemoryBytes = 1024L * 1024 * 1024;
    internal const long SqlServerMemoryBytes = 3L * 1024 * 1024 * 1024;
    internal const long NativeOpenFileLimit = 16_384;

    // WHY: Server buffer sizes do not constrain glibc's separate allocator arenas under connection/DDL churn.
    // Restrict arena proliferation only in the owned native servers; this is not an allocation-byte limit.
    internal const string NativeAllocatorArenaLimit = "2";

    internal const long ConnectionDeadlineSeconds = 31_536_000;
    internal const long MariaDbLockWaitSeconds = 100_000_000;
    internal const long MySqlLockWaitSeconds = 1_073_741_824;

    private static readonly Lazy<GraphDockerOperatingSystem> s_operatingSystem = new(() =>
    {
        var configured = new GraphDockerOperatingSystem(NativeContainerSettings.OS);

        // WHY: A builder's constructor caches its first client before WithDockerEndpoint can run.
        // Install the supported process-local default first; never mutate the private URI cache.
        NativeContainerSettings.OS = configured;

        return configured;
    });

    /// <summary>Gets the endpoint installed before any owned builder is constructed.</summary>
    internal static DockerAuthentication DockerEndpoint => s_operatingSystem.Value.DockerEndpointAuthConfig;

    /// <summary>Shares one compact PostgreSQL profile between functional tests and explicit benchmarks.</summary>
    internal static string[] PostgresArguments =>
    [
        "postgres",
        "-c", "shared_buffers=64MB",
        "-c", "work_mem=1MB",
        "-c", "temp_buffers=1MB",
        "-c", "maintenance_work_mem=32MB",
        "-c", "max_connections=128",
        "-c", "track_activity_query_size=65536",
        "-c", "statement_timeout=0",
        "-c", "lock_timeout=0",
        "-c", "idle_in_transaction_session_timeout=0",
    ];

    /// <summary>Installs the client default before any owned builder can populate the URI cache.</summary>
    internal static void InitializeDocker()
    {
        // WHY: Lazy publication coordinates simultaneous factories without discovering Docker during listing.
        _ = s_operatingSystem.Value;
    }

    /// <summary>Bounds a database server's resident and swap allocation without changing global
    /// Docker settings.</summary>
    internal static void ConfigureMemory(
        ContainerParameters parameters,
        long memoryBytes
    )
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(memoryBytes);
        parameters.HostConfig ??= new ContainerHostConfig();

        // WHY: A memory ceiling without a matching swap ceiling can trade OOM for unbounded host thrashing.
        parameters.HostConfig.Memory = memoryBytes;
        parameters.HostConfig.MemorySwap = memoryBytes;

        // WHY: Testcontainers fills these parameters outside this code; the annotation alone does not prove
        // that labels exist.
        // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
        parameters.Labels ??= new ContainerLabels();
        parameters.Labels["io.doka.graph.server-policy"] = "bounded-v1";
    }

    /// <summary>Owns the native descriptor budget without changing unrelated requested process limits.</summary>
    internal static void ConfigureNativeLimits(
        ContainerParameters parameters
    )
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var previous = parameters.HostConfig?.Ulimits;
        var limits = new ContainerUlimits();

        if (previous is not null)
        {
            // WHY: Scan the existing indexed limits while retaining every unrelated native limit in order.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < previous.Count; index++)
            {
                var limit = previous[index];

                if (!string.Equals(limit.Name, "nofile", StringComparison.Ordinal))
                {
                    limits.Add(limit);
                }
            }
        }

        // WHY: MySQL needs 10 + 128 + 2 * 4000 = 8138 descriptors for the retained native cache profile.
        // Own both bounds instead of inheriting a smaller daemon default and silently shrinking those caches.
        limits.Add(
            new ContainerUlimit
            {
                Name = "nofile",
                Soft = NativeOpenFileLimit,
                Hard = NativeOpenFileLimit,
            });

        parameters.HostConfig ??= new ContainerHostConfig();
        parameters.HostConfig.Ulimits = limits;
    }

    /// <summary>Uses each engine's supported maximum; only MariaDB's InnoDB value denotes actual infinity.</summary>
    internal static string[] MySqlArguments(
        bool mariaDb,
        bool nativeForeignKeys = false
    )
    {
        var common = new[]
        {
            "--character-set-server=utf8mb4",
            "--collation-server=utf8mb4_unicode_ci",
            "--connect-timeout=31536000",
            "--net-read-timeout=31536000",
            "--net-write-timeout=31536000",
            "--lock-wait-timeout=31536000",
            mariaDb
                ? "--innodb-lock-wait-timeout=100000000"
                : "--innodb-lock-wait-timeout=1073741824",
            "--innodb-buffer-pool-size=134217728",
            "--innodb-log-buffer-size=16777216",
            "--max-connections=128",
            "--read-buffer-size=131072",
            "--read-rnd-buffer-size=262144",
            "--sort-buffer-size=262144",
            "--join-buffer-size=262144",
            "--tmp-table-size=16777216",
            "--max-heap-table-size=16777216",
            "--key-buffer-size=8388608",
            "--thread-cache-size=8",
            "--open-files-limit=" + NativeOpenFileLimit.ToString(CultureInfo.InvariantCulture),
        };

        // WHY: These are distinct engine caches; using one engine's option on the other prevents startup.
        // MySQL reparses stored CHECK literals when table handles reopen, and under NO_BACKSLASH_ESCAPES it fails on
        // a literal with a quote (bugs #111892 and #112179). Preserve its native table-cache sizing, but do not split
        // it: a connection uses only its own partition, by default 250 of 4000 handles, so tables of other cases evict
        // the handle between two statements. This suite fills all 4000. One partition evicts the oldest handle of all.
        // https://dev.mysql.com/doc/refman/8.4/en/server-system-variables.html#sysvar_table_open_cache_instances
        return mariaDb
            ?
            [
                .. common,
                "--table-open-cache=256",
                "--table-definition-cache=400",
                "--aria-pagecache-buffer-size=16777216",
            ]
            : nativeForeignKeys
                ?
                [
                    .. common,
                    "--table-open-cache-instances=1",
                    "--temptable-max-ram=33554432",
                    "--temptable-max-mmap=0",

                    // WHY: Graph adjacency requires InnoDB foreign key handling on MySQL 9.6 and later; the
                    // default SQL-layer handling can leave rows of a cascading delete behind.
                    "--innodb-native-foreign-keys=ON",
                ]
                :
                [
                    .. common,
                    "--table-open-cache-instances=1",
                    "--temptable-max-ram=33554432",
                    "--temptable-max-mmap=0",
                ];
    }

    /// <summary>Rejects a silently clamped or ignored native startup configuration before cases run.</summary>
    internal static void ValidateMySqlFacts(
        bool mariaDb,
        ServerSettingValues values
    )
    {
        ArgumentNullException.ThrowIfNull(values);
        long[] expected =
        [
            ConnectionDeadlineSeconds,
            mariaDb
                ? MariaDbLockWaitSeconds
                : MySqlLockWaitSeconds,
            ConnectionDeadlineSeconds,
            ConnectionDeadlineSeconds,
            ConnectionDeadlineSeconds,
            128L * 1024 * 1024,
            16L * 1024 * 1024,
            128,
            mariaDb
                ? 256
                : 4000,
            mariaDb
                ? 400
                : 2000,
            NativeOpenFileLimit,
        ];

        string[] names =
        [
            "connect_timeout", "innodb_lock_wait_timeout", "lock_wait_timeout", "net_read_timeout",
            "net_write_timeout", "innodb_buffer_pool_size", "innodb_log_buffer_size", "max_connections",
            "table_open_cache", "table_definition_cache", "open_files_limit",
        ];

        if (values.Count != expected.Length)
        {
            throw new InvalidOperationException("The owned native server returned an incomplete policy fact row.");
        }

        for (var index = 0; index < expected.Length; index++)
        {
            if (values[index] != expected[index])
            {
                throw new InvalidOperationException(
                    "The owned native server did not preserve "
                    + names[index]
                    + ": expected "
                    + expected[index]
                        .ToString(CultureInfo.InvariantCulture)
                    + ", observed "
                    + values[index]
                        .ToString(CultureInfo.InvariantCulture)
                    + ".");
            }
        }
    }
}
