namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    /// <summary>Releases the real holder before draining its waiter while retaining the first failure.</summary>
    internal static async Task<Exception?> FinishWaitAsync(
        IDbContextTransaction holder,
        IDbContextTransaction writer,
        Task<int>? pending,
        Exception? failure
    )
    {
        failure = await RollbackAsync(holder, failure);

        if (pending is not null)
        {
            try
            {
                await pending;
            }
            catch (Exception cleanup)
            {
                if (!ReferenceEquals(failure, cleanup))
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }
        }

        failure = await RollbackAsync(writer, failure);

        return failure;

        static async Task<Exception?> RollbackAsync(
            IDbContextTransaction transaction,
            Exception? currentFailure
        )
        {
            if (transaction.GetDbTransaction()
                .Connection is null)
            {
                return currentFailure;
            }

            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                return GraphReadCleanup.Combine(currentFailure, cleanup);
            }

            return currentFailure;
        }
    }

    private static async Task OpenAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, false, cancellationToken);
    }

    /// <summary>Creates an independent observer on the same server with the shared lock observation gate.</summary>
    internal static WriterReadBasisContext Observer(
        NativeDatabase database
    )
    {
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        var context = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(context);

        return context;
    }

    private static async Task<int> InsertOriginalAsync(
        NativeContext context,
        Type rowType,
        Guid id,
        string from,
        string to,
        string name,
        bool enabled,
        CancellationToken cancellationToken,
        long graph = 7
    )
    {
        var metadata = context.Model.FindEntityType(rowType)!;
        var table = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var helper = context.GetService<ISqlGenerationHelper>();
        var values = new Dictionary<string, object>
        {
            ["Graph"] = graph,
            ["Tenant"] = 1L,
            ["StorageId"] = id,
            ["From"] = from,
            ["To"] = to,
            ["Name"] = name,
            ["Enabled"] = enabled,
            ["Deleted"] = false,
            ["Payload"] = "competitor",
        };

        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        List<string> columns = [];
        List<string> parameters = [];

        foreach (var (propertyName, value) in values)
        {
            var property = metadata.FindProperty(propertyName)!;
            var parameter = "value" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            columns.Add(helper.DelimitIdentifier(property.GetColumnName(table)!));
            parameters.Add($$"""@{{parameter}}""");
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        parameter,
                        value,
                        false));
        }

        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(table.Name, table.Schema)}} ({{string.Join(", ", columns)}})
            VALUES ({{string.Join(", ", parameters)}})
            """;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Inserts an explicit adversarial fixture row using its actual scalar mappings and physical columns.
    /// </summary>
    private static Task<int> InsertPhysicalRowAsync(
        NativeContext context,
        GraphAdjacencyTableDescriptor table,
        IReadOnlyDictionary<string, object> row,
        CancellationToken cancellationToken
    )
    {
        var metadata = context.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var helper = context.GetService<ISqlGenerationHelper>();
        List<string> columns = [];
        List<string> values = [];
        List<MySqlGraphParameter> parameters = [];

        foreach (var property in metadata.GetProperties())
        {
            var name = "value" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    row.GetValueOrDefault(property.Name),
                    property.IsNullable));

            columns.Add(helper.DelimitIdentifier(property.GetColumnName(store)!));
            values.Add($$"""@{{name}}""");
        }

        return ExecuteSetupAsync(
            context,
            $$"""
            INSERT INTO {{helper.DelimitIdentifier(table.TableName, table.Schema)}}
            ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", values)}})
            """,
            parameters,
            cancellationToken);
    }

    private static string IncludeNoAutoValueOnZero(
        string mode
    )
    {
        if (mode
            .Split(',')
            .Contains("NO_AUTO_VALUE_ON_ZERO", StringComparer.Ordinal))
        {
            return mode;
        }

        return mode.Length is 0
            ? "NO_AUTO_VALUE_ON_ZERO"
            : mode + ",NO_AUTO_VALUE_ON_ZERO";
    }

    private static async Task<string> StringScalarAsync(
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
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Executes fixture-owned setup with delimited metadata identifiers and actual mapped parameters.
    /// </summary>
    private static async Task<int> ExecuteSetupAsync(
        NativeContext context,
        string sql,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        Exception? failure = null;
        var affected = 0;

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            // WHY: Bind setup parameters in the declared native parameter-list order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < parameters.Count; index++)
            {
                var parameter = parameters[index];
                command.Parameters.Add(
                    parameter.Mapping.CreateParameter(
                        command,
                        parameter.Name,
                        parameter.Value,
                        parameter.IsNullable));
            }

            affected = await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await context.Database.CloseConnectionAsync();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);

        return affected;
    }

    private static string Table(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role
    )
    {
        var table = descriptor.Adjacency!.Tables.Single(candidate => candidate.Role == role);

        return context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table.TableName, table.Schema);
    }

    private static Task<long> CountRoleAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        context,
        $$"""SELECT COUNT(*) FROM {{Table(context, descriptor, role)}}""",
        cancellationToken);

    private static Task<long> CountAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        context,
        $$"""
        SELECT COUNT(*) FROM {{
            context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table)
        }} WHERE `Graph` = 7 AND `Tenant` = 1
        """,
        cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            return Convert.ToInt64(
                await GraphTemporaryWorksetTests.ScalarAsync(context, sql, cancellationToken),
                CultureInfo.InvariantCulture);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }
}
