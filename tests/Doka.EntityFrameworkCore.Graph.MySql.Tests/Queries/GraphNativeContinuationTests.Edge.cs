using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    private static SeekEdge Edge(
        long id,
        long graph,
        long from,
        string prefix,
        bool keep,
        bool visible
    ) => new()
    {
        GraphId = graph,
        Id = id,
        From = from,
        To = from == 1
            ? 3
            : 4,
        Prefix = prefix,
        Order = id,
        Converted = new SeekLocator(id),
        GuidLocator = new Guid(
            checked((int)(id * 65537)),
            (short)(id % 3),
            (short)(0x1000 + id % 7),
            0x80,
            0,
            0,
            0,
            0,
            0,
            0,
            1),
        Keep = keep,
        Visible = visible,
    };

    private static string ProfilePrefix(
        string profile,
        int index
    ) => profile == "text"
        ? (index % 4) switch { 0 => "a", 1 => "A", 2 => "\u00e9", _ => "E" }
        : "shared-prefix";

    private static NativeContext CreateContext(
        NativeDatabase database,
        string profile
    )
    {
        var context = database.CreateContext();

        if (profile == "binary-guid")
        {
            // WHY: The pinned native binary mapping delegates GUID transport to the host connection format.
            var connectionString = context.Database.GetConnectionString()
                ?? throw new InvalidOperationException("The owned native fixture has no configured connection string.");

            var connection = new MySqlConnectionStringBuilder(connectionString)
            {
                GuidFormat = MySqlGuidFormat.Binary16,
            };

            context.Database.SetConnectionString(connection.ConnectionString);
        }

        return context;
    }

    private static async Task<long[]> StoredOrderAsync(
        NativeContext context,
        string profile,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        var order = profile switch
        {
            "converted" => "`Converted`",
            "binary-guid" or "text-guid" or "native-guid" => "`GuidLocator`",
            _ => "`Prefix`,`Order`",
        };

        command.CommandText = $$"""
            SELECT `Id` FROM `SeekEdges` WHERE `GraphId`=7 AND `From`=1 AND `Keep`=1 AND `Visible`=1
            ORDER BY {{order}}
            """;

        List<long> values = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetInt64(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private static async Task<List<MySqlExplainFacts.SelectPlanRow>> ExplainAsync(
        NativeContext context,
        NativeCommandObservation observed,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();

        // WHY: MariaDB's JSON diagnostic can contain SQL-style binary escapes that are not JSON escapes.
        // Native tabular SELECT/table metadata carries this proof without interpreting those SQL leaves.
        command.CommandText = $$"""{{MySqlExplainFacts.TraditionalPrefix(context)}}{{observed.Sql}}""";

        var observedParameters = observed.Parameters;

        // WHY: Replay the captured statement parameters in their original binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < observedParameters.Count; parameterIndex++)
        {
            var observedParameter = observedParameters[parameterIndex];
            var parameter = (MySqlParameter)command.CreateParameter();
            parameter.ParameterName = observedParameter.Name;
            parameter.DbType = observedParameter.DbType;
            parameter.Value = observedParameter.Value ?? DBNull.Value;
            parameter.Size = observedParameter.Size;
            parameter.Precision = observedParameter.Precision;
            parameter.Scale = observedParameter.Scale;

            if (Enum.TryParse<MySqlDbType>(observedParameter.NativeType, out var nativeType))
            {
                parameter.MySqlDbType = nativeType;
            }

            command.Parameters.Add(parameter);
        }

        return await MySqlExplainFacts.ReadTraditionalSelectPlanAsync(command, cancellationToken);
    }

    private sealed record TightCursorObservation(
        long[] Values,
        long[] HeldAfterBatches,
        bool Eof,
        Exception? Error,
        NativeCommandObservation[] LastCommands,
        long BeforeCursorDispose,
        long AfterCursorDispose
    );

    /// <summary>A dedicated multigraph keeps logical identity separate from every physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekGraph : GraphAccess<long, long, long>;

    /// <summary>The mapped physical instance population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the scoped graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>A node with an independent physical address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekNode : INativeHostEntity
    {
        /// <summary>Records construction independently of the graph materialization observer.</summary>
        public SeekNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical primary key.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the logical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>An original with deliberately independent logical and physical identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekEdge : INativeHostEntity
    {
        /// <summary>Records construction independently of the graph materialization observer.</summary>
        public SeekEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independent logical multiedge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical source node.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the canonical target node.</summary>
        public long To { get; set; }

        /// <summary>Gets or sets the native collated address prefix.</summary>
        public string Prefix { get; set; } = "";

        /// <summary>Gets or sets the numeric physical suffix.</summary>
        public long Order { get; set; }

        /// <summary>Gets or sets the native GUID address.</summary>
        public Guid GuidLocator { get; set; }

        /// <summary>Gets or sets the explicitly converted fallback address.</summary>
        public SeekLocator Converted { get; set; }

        /// <summary>Gets or sets source population participation.</summary>
        public bool Keep { get; set; }

        /// <summary>Gets or sets ordinary EF global-filter participation.</summary>
        public bool Visible { get; set; }
    }

    /// <summary>A physical host key whose provider order deliberately reverses its model value.</summary>
    public readonly record struct SeekLocator(long Value);

    /// <summary>Provides the host's reversible codec; Graph must retain its OFFSET reference for it.</summary>
    public sealed class LocatorConverter : ValueConverter<SeekLocator, long>
    {
        /// <summary>Declares a fixed, lossless reverse-order mapping without graph-specific conversion.</summary>
        public LocatorConverter() : base(value => 20000 - value.Value, value => new SeekLocator(20000 - value)) { }
    }
}
