namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves genuine current native points independently of the Host's ordinary RR snapshot.</summary>
public sealed partial class GraphCurrentPointVisibilityTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphCurrentPointVisibilityTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets fresh ordinary-view control and already established old-view schedules.</summary>
    public static TheoryData<string, bool> SnapshotCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false);
                result.Add(targets[index].Alias, true);
            }

            return result;
        }
    }

    /// <summary>Gets independent Graph and direct-PK controls under explicitly enabled snapshot isolation.</summary>
    public static TheoryData<string, bool, bool> OnSnapshotCases
    {
        get
        {
            var result = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false, false);
                result.Add(targets[index].Alias, false, true);
                result.Add(targets[index].Alias, true, false);
                result.Add(targets[index].Alias, true, true);
            }

            return result;
        }
    }

    private static object? Describe(
        Exception? failure
    ) => failure is null
        ? null
        : new
        {
            type = failure.GetType()
                .FullName,
            failure.Message,
            nativeNumber = failure is MySqlException native
                ? (int?)native.Number
                : null,
        };

    private static async Task ExecuteAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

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

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(cancellationToken);

        if (value is null or DBNull)
        {
            throw new InvalidOperationException("The actual native visibility observation is absent.");
        }

        return Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }
}
