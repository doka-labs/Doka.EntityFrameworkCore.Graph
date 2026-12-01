namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphInstalledWorksetTests
{
    private static readonly string[] s_expectedString172181271 = ["1:7:2", "1:8:1", "2:7:1"];
    private static readonly string[] s_expectedString171181271 = ["1:7:1", "1:8:1", "2:7:1"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphInstalledWorksetTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> AbortModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static async Task<long> TotalRowsAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        long total = 0;

        foreach (var table in new[] { "NativeWorkOwner", "NativeWorkVisited", "NativeWorkCurrent", "NativeWorkNext" })
        {
            var count = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                $$"""SELECT COUNT(*) FROM `{{table}}`""",
                cancellationToken);

            total += Convert.ToInt64(count, CultureInfo.InvariantCulture);
        }

        return total;
    }

    private static async Task<string[]> OwnerScopesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT CONCAT(G0,':',G1,':',COUNT(*)) FROM NativeWorkOwner GROUP BY G0,G1 ORDER BY G0,G1
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private sealed class OwnerCompletionFailure : DbCommandInterceptor
    {
        internal OwnerCompletionFailure(
            bool nativeTimeout
        )
        {
            Failure = NativeCompletionFault.Create(nativeTimeout, "Observed post-owner-INSERT completion failure.");
        }

        internal bool Triggered { get; private set; }
        internal int? NativeCount { get; private set; }
        internal long? RowsBeforeFailure { get; private set; }
        internal Exception Failure { get; }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered
                && command.CommandText.StartsWith("INSERT INTO `NativeWorkOwner` ", StringComparison.Ordinal))
            {
                Triggered = true;
                NativeCount = result;
                await using var observed = command.Connection!.CreateCommand();
                observed.Transaction = command.Transaction;
                observed.CommandText = "SELECT COUNT(*) FROM `NativeWorkOwner`";
                RowsBeforeFailure = Convert.ToInt64(
                    await observed.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                throw Failure;
            }

            return result;
        }
    }
}
