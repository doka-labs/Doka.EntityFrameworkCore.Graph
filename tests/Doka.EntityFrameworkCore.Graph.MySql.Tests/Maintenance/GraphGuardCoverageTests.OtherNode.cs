namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Uses a separate physical composite principal with the same canonical Unicode node domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OtherNode : INativeHostEntity
    {
        /// <summary>Records actual Host construction during the scalar-only operations.</summary>
        public OtherNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the first complete physical locator coordinate.</summary>
        public int Partition { get; set; }

        /// <summary>Gets or sets the second complete physical locator coordinate.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the graph-instance scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical native Unicode node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Uses two physically separate node sources to expose isolated canonical collisions.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CollisionGraph : GraphAccess<long, string, Guid>;

    /// <summary>Uses two real participation aliases of one physical node for native principal comparison.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasGraph : GraphAccess<long, string, Guid>;

    /// <summary>Uses a virtual Unicode family coordinate with native case/accent comparison.</summary>
    /// <param name="Family">The native family value.</param>
    /// <param name="Id">The mapped node identity.</param>
    public readonly record struct UnicodeNodeKey(
        string Family,
        string Id
    );

    /// <summary>Uses Unicode virtual families without an artificial Host family column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnicodeLiteralGraph : GraphAccess<long, UnicodeNodeKey, Guid>;

    /// <summary>Uses a virtual family coordinate without inventing a physical Host column.</summary>
    /// <param name="Family">The canonical family discriminator.</param>
    /// <param name="Id">The mapped native identity within the family.</param>
    public readonly record struct LiteralNodeKey(
        byte Family,
        string Id
    );

    /// <summary>Maps one literal family through the actual named-edge local acquisition.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGraph : GraphAccess<long, LiteralNodeKey, Guid>;

    private sealed class SyntheticIndexColumns : DbCommandInterceptor
    {
        internal Dictionary<string, string[]> Expected { get; } = new(StringComparer.Ordinal);
        internal bool Armed { get; set; }
        internal bool Applied { get; private set; }
        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.Contains("information_schema.STATISTICS", StringComparison.Ordinal)
                || command
                    .Parameters
                    .Cast<DbParameter>()
                    .All(parameter => !(parameter.Value is "MaintNodes")))
            {
                return ValueTask.FromResult(result);
            }

            var columns = command
                .Parameters
                .Cast<DbParameter>()
                .FirstOrDefault(parameter =>
                    parameter.Value is string name && Expected.ContainsKey(name))
                ?.Value is string index
                ? Expected[index]
                : [];

            var row = -1;
            Applied = true;
            Reader = new MaintenanceReader(
                result,
                onRow: () => row++,
                strings: ordinal =>
                    result
                        .GetName(ordinal)
                        .Equals("COLUMN_NAME", StringComparison.OrdinalIgnoreCase)
                    && (uint)row < (uint)columns.Length
                        ? columns[row]
                        : result.GetString(ordinal));

            return ValueTask.FromResult<DbDataReader>(Reader);
        }
    }

    private sealed class SyntheticLiteralResult : DbCommandInterceptor
    {
        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsLiteralEquality(command.CommandText))
            {
                Reader = new MaintenanceReader(result, boolean: true);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class SyntheticStructureResult : DbCommandInterceptor
    {
        private readonly bool _forge;

        public SyntheticStructureResult(
            bool forge
        )
        {
            _forge = forge;
        }

        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("(SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains("`SourceControlEdges`", StringComparison.Ordinal)
                && command.CommandText.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal))
            {
                Assert.Equal(4, result.FieldCount);
                Reader = new MaintenanceReader(
                    result,
                    booleans: ordinal => (!_forge || ordinal != 1) && result.GetBoolean(ordinal));

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class TargetInterference : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal bool Invoked { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.StartsWith("UPDATE `Maint_Scope`", StringComparison.Ordinal)
                || !command.CommandText.Contains("`ActiveGeneration`", StringComparison.Ordinal))
            {
                return result;
            }

            Armed = false;
            Invoked = true;
            await using var interference = command.Connection?.CreateCommand()
                ?? throw new InvalidOperationException("The actual native publication connection is absent.");

            interference.Transaction = command.Transaction;
            interference.CommandText = """
            UPDATE `Maint_Scope` SET `TargetGeneration` = NULL, `TargetShape` = NULL
            WHERE `S0` = 7
            """;

            await interference.ExecuteNonQueryAsync(cancellationToken);

            return result;
        }
    }
}
