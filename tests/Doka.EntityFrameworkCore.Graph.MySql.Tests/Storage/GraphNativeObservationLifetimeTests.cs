namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains the actual Graph frame while genuine tableless native observations are pending.</summary>
public sealed partial class GraphNativeObservationLifetimeTests
{
    private const string CatalogSql = """
        SELECT TABLE_NAME
        FROM information_schema.TABLES
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @metadataTable
        """;

    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeObservationLifetimeTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both actual native scalar paths and every serialized scope transition.</summary>
    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var path in new[] { "equality", "ordering" })
                {
                    foreach (var action in new[] { "effect", "complete", "compensate", "dispose" })
                    {
                        result.Add(targets[index].Alias, path, action);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Gets both typed observation owner kinds on qualified native profiles.</summary>
    public static TheoryData<string, string> OwnerCases => NativeCases(["scalar", "metadata"]);

    /// <summary>Gets actual catalog dispatch and original-reader cleanup suspension.</summary>
    public static TheoryData<string, string> CatalogCases => NativeCases(["executing", "cleanup"]);

    /// <summary>Gets foreign-frame and same-model foreign-table rejection.</summary>
    public static TheoryData<string, string> ForeignCases => NativeCases(["frame", "metadata"]);

    private static TheoryData<string, string> NativeCases(
        string[] variants
    )
    {
        var result = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            foreach (var variant in variants)
            {
                result.Add(targets[index].Alias, variant);
            }
        }

        return result;
    }

    private static IEntityType RequiredMetadata(
        NativeContext context
    ) => context.Model.FindEntityType(typeof(NativeGraphInstance))
        ?? throw new InvalidOperationException("The actual native instance table is absent.");

    private static ValueTask<MySqlGraphPhysicalSource.Range> AcquireRangeAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native instance locator is absent.");

        return MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [key] = 702L },
            cancellationToken);
    }

    private static MySqlGraphMutationScope.NativeObservation BeginObservation(
        MySqlGraphMutationScope frame,
        MySqlGraphPhysicalSource.Range range,
        IEntityType metadata,
        string kind,
        CancellationToken cancellationToken
    ) => kind == "scalar"
        ? frame.BeginNativeScalarObservation(cancellationToken)
        : frame.BeginNativeMetadataObservation(range, metadata, cancellationToken);

    private static async Task ObserveCatalogAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphPhysicalSource.Range range,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeMetadataObservation(range, metadata, cancellationToken);
        var owner = new MySqlGraphNativeMetadataReader(frame);
        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The actual native catalog text mapping is absent.");

        var table = metadata.GetTableName()
            ?? throw new InvalidOperationException("The actual native catalog table is absent.");

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var found = false;

        try
        {
            var dispatched = await owner.ReadAsync(
                CatalogSql,
                [new MySqlGraphParameter("metadataTable", mapping, table, false)],
                cancellationToken);

            reader = dispatched.Reader;
            var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            found = await native.ReadAsync(cancellationToken)
                && native.GetString(0) == table
                && !await native.ReadAsync(cancellationToken);

            owner.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await owner.DisposeAsync(reader, failure);
        GraphReadCleanup.Throw(failure);
        range.RequireCurrent(frame);

        if (!found)
        {
            throw new InvalidOperationException("The actual native table catalog returned no exact row.");
        }
    }

    private sealed class ScalarSuspension : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal bool NativeCommand { get; private set; }
        internal int Calls { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && IsActualScalar(command.CommandText))
            {
                Armed = false;
                NativeCommand = command is MySqlCommand;
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsActualScalar(command.CommandText))
            {
                NativeReader = result;
            }

            return ValueTask.FromResult(result);
        }

        private static bool IsActualScalar(
            string sql
        ) => sql.StartsWith("SELECT ", StringComparison.Ordinal)
            && sql.Contains("@literal0", StringComparison.Ordinal)
            && !sql.Contains(" FROM ", StringComparison.Ordinal);
    }
}
