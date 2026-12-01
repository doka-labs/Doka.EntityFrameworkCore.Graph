namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    internal static async Task SeedProofAsync(
        NativeContext host,
        bool advance,
        CancellationToken cancellationToken
    )
    {
        await SeedAsync(host, cancellationToken);
        var maria = await GraphHostLifetimeFixture.CreateAsync(host, "LocalProofLifetimes", cancellationToken);
        var lifetime = await GraphHostLifetimeFixture.NextAsync(host, "LocalProofLifetimes", cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `LocalProofOwners` (`Id`,`Revision`,`Incarnation`) VALUES (7,{0},{1})""",
            new object[] { "state-" + lifetime.ToString(CultureInfo.InvariantCulture), lifetime },
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeAccessRules` (`Id`,`GraphId`,`NodeId`,`TenantId`)
            VALUES (1,7,1,0),(2,7,2,0),(3,7,3,0)
            """,
            cancellationToken);

        await GraphHostLifetimeFixture.ExecuteDdlAsync(
            host,
            $$"""
            CREATE TRIGGER `LocalProofRuleRemoved` AFTER DELETE ON `NativeAccessRules` FOR EACH ROW
            {{GraphHostLifetimeFixture.AdvanceOwnerSql(
                maria,
                "LocalProofLifetimes",
                "LocalProofOwners",
                "OLD.`GraphId`")}}
            """,
            cancellationToken);

        if (advance)
        {
            await GraphHostLifetimeFixture.ExecuteDdlAsync(
                host,
                $$"""
                CREATE TRIGGER `LocalProofEdgeAdded` AFTER INSERT ON `NativeEdges` FOR EACH ROW
                {{GraphHostLifetimeFixture.AdvanceOwnerSql(
                    maria,
                    "LocalProofLifetimes",
                    "LocalProofOwners",
                    "NEW.`GraphId`")}}
                """,
                cancellationToken);

            await GraphHostLifetimeFixture.ExecuteDdlAsync(
                host,
                $$"""
                CREATE TRIGGER `LocalProofEdgeRemoved` AFTER DELETE ON `NativeEdges` FOR EACH ROW
                {{GraphHostLifetimeFixture.AdvanceOwnerSql(
                    maria,
                    "LocalProofLifetimes",
                    "LocalProofOwners",
                    "OLD.`GraphId`")}}
                """,
                cancellationToken);
        }
    }

    internal static Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO `NativeGraphs` (`Id`)
        VALUES (7);INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`)
        VALUES (7,1,0,1),(7,2,0,1),(7,3,0,1)
        """,
        cancellationToken);

    internal static Task SeedOriginalAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`,`Payload`)
        VALUES (7,1,2,0,1,'value')
        """,
        cancellationToken);

    /// <summary>Captures the real failed native owner command without replacing or throwing its exception.</summary>
    private sealed class NativeOwnerFailure : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal Exception? Failure { get; private set; }
        internal int Failures { get; private set; }
        internal string Sql { get; private set; } = string.Empty;

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && command.CommandText.Contains("LocalProofOwners", StringComparison.Ordinal)
                && command.CommandText.EndsWith(" FOR UPDATE", StringComparison.Ordinal))
            {
                Failures++;
                Failure ??= eventData.Exception;
                Sql = command.CommandText;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Defines the real mapped graph used by the original writer controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalGraph : GraphAccess<long, long>;

    /// <summary>Declares independently named originals and explicit kinds within one mixed graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalNamedGraph : GraphAccess<long, long, long>;

    /// <summary>Declares one actual mapped TPH leaf as its original edge source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalTphGraph : GraphAccess<long, long, long>;

    /// <summary>Maps one logical named relationship independently of its generated physical row locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class LocalOriginal
    {
        /// <summary>Gets or sets the generated native row locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the independently supplied logical edge identity.</summary>
        public long LogicalId { get; set; }

        /// <summary>Gets or sets the complete graph population key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete source node key.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the complete target node key.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the explicitly mapped original structural kind.</summary>
        public EdgeKind Kind { get; set; }
    }

    /// <summary>Selects the actual mapped leaf whose discriminator the native writer must preserve.</summary>
    public sealed class LocalTphOriginal : LocalOriginal;

    /// <summary>Declares nonlocal Rule membership with a selected native Host proof.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalProofGraph : GraphAccess<long, long>;

    /// <summary>Owns an opaque Host revision and a native nonreusing lifetime for the protected fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalProofOwner : INativeHostEntity
    {
        /// <summary>Records unexpected entity construction during observed Graph operations.</summary>
        public LocalProofOwner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete graph population identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-native opaque revision.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets the native nonreusing lifetime.</summary>
        public long Incarnation { get; set; }
    }
}
