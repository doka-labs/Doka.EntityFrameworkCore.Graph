namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires actual native workspace completion independently of Host aggregate results.</summary>
public sealed partial class GraphNativeWorkspaceCommandTests
{
    private static readonly int[] s_expectedInt0 = [0];
    private static readonly int[] s_expectedInt01 = [0, 1];
    private readonly GraphDatabaseFixture _servers;

    public GraphNativeWorkspaceCommandTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Runs each ownership and cleanup schedule on every selected real server.</summary>
    public static TheoryData<string, string> Schedules
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var schedule in new[]
                    {
                        "success",
                        "forge-result",
                        "suppress-create",
                        "throw-create",
                        "cancel-create",
                        "mutate-insert",
                        "suppress-drop",
                        "primary-cleanup",
                    })
                {
                    result.Add(target.Alias, schedule);
                }
            }

            return result;
        }
    }

    /// <summary>Runs the existing query-lease counterpart without inventing a mutation frame.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Checks initialized nonnull, NULL and rejected-input recipes on each real server.</summary>
    public static TheoryData<string, string> InputRecipes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "native");
                result.Add(target.Alias, "null");
                result.Add(target.Alias, "mutate");
            }

            return result;
        }
    }

    /// <summary>Separates actual ADO failures from Host error replacement on a real query lease.</summary>
    public static TheoryData<string, string> FailureOrigins
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "native-known");
                result.Add(target.Alias, "native-unknown");
                result.Add(target.Alias, "host-executing");
            }

            return result;
        }
    }

    private static async Task<MySqlException> ExistingTableErrorAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var name = "UnrelatedFailure_"
            + Guid
                .NewGuid()
                .ToString("N");

        await MaintenanceFixture.ExecuteAsync(context, CreateSql(name), cancellationToken);

        try
        {
            var failure = await Record.ExceptionAsync(async () =>
                await MaintenanceFixture.ExecuteAsync(context, CreateSql(name), cancellationToken));

            var native = Assert.IsType<MySqlException>(failure);
            Assert.Equal(1050, native.Number);

            return native;
        }
        finally
        {
            await MaintenanceFixture.ExecuteAsync(context, DropSql(name), cancellationToken);
        }
    }

    private static string CreateSql(
        string name
    ) => $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` BIGINT NOT NULL) ENGINE=InnoDB""";

    private static string DropSql(
        string name
    ) => $$"""DROP TEMPORARY TABLE `{{name}}`""";

    private static Task ProtectAsync(
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    ) => GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);

    private static async Task<long?> CountAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ScalarAsync(context, $$"""SELECT COUNT(*) FROM `{{name}}`""", cancellationToken);
        }
        catch (MySqlException failure) when (failure.Number == 1146)
        {
            return null;
        }
    }

    private static Task<long> SumAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    ) => ScalarAsync(context, $$"""SELECT COALESCE(SUM(`Value`), 0) FROM `{{name}}`""", cancellationToken);

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private sealed class FailureOriginFault : DbCommandInterceptor
    {
        private readonly string _name;
        private readonly string _schedule;

        public FailureOriginFault(
            string name,
            string schedule
        )
        {
            _name = name;
            _schedule = schedule;
        }

        internal bool Armed { get; set; }
        internal MySqlException? Replacement { get; set; }
        internal Exception? Original { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command)
                && _schedule is "host-executing")
            {
                throw Replacement!;
            }

            return ValueTask.FromResult(result);
        }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                Original = eventData.Exception;

                return Task.FromException(Replacement!);
            }

            return Task.CompletedTask;
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.Contains($$"""`{{_name}}`""", StringComparison.Ordinal);
    }

    private sealed class InputCounter
    {
        internal int Calls { get; private set; }

        internal long Encode(
            long value
        )
        {
            Calls++;

            return value + 100;
        }
    }

    private sealed class RecipeFault : DbCommandInterceptor
    {
        private readonly bool _mutate;
        private readonly string _name;

        public RecipeFault(
            string name,
            bool mutate
        )
        {
            _name = name;
            _mutate = mutate;
        }

        internal bool Armed { get; set; } = true;
        internal MySqlParameter? Observed { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && command.CommandText.StartsWith($$"""INSERT INTO `{{_name}}`""", StringComparison.Ordinal))
            {
                var parameter = Assert.IsType<MySqlParameter>(command.Parameters[0]);
                Observed = parameter.Clone();

                if (_mutate)
                {
                    parameter.Value = 999L;
                }
            }

            return ValueTask.FromResult(result);
        }
    }
}
