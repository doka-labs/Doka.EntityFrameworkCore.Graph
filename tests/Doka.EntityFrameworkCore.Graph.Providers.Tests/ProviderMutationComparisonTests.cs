namespace Doka.Graph.Providers.Tests;

/// <summary>Compares complete mutation paths through native storage and the public effect consumers.</summary>
public sealed partial class ProviderMutationComparisonTests
{
    private static readonly string[] s_expectedProviderMutationComparison1 = ["first", "second"];
    private static readonly string[] s_expectedProviderMutationComparison2 = ["edge", "edge"];
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderMutationComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets native finite-source cases for both explicitly selected V12 representations.</summary>
    public static TheoryData<string, int, bool> Inputs
    {
        get
        {
            var data = new TheoryData<string, int, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source, false);
                    data.Add(target.Alias, source, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets every finite input form with plain or explicitly mapped data.</summary>
    public static TheoryData<string, int, bool, bool> OrdinaryInputs
    {
        get
        {
            var data = new TheoryData<string, int, bool, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source, false, false);
                    data.Add(target.Alias, source, false, true);
                    data.Add(target.Alias, source, true, false);
                    data.Add(target.Alias, source, true, true);
                }
            }

            return data;
        }
    }

    /// <summary>
    /// Gets the strategies for targets whose shared edge key takes a supplied key; ProviderSuppliedIdentityTests covers
    /// the SQL Server IDENTITY that refuses it.
    /// </summary>
    public static TheoryData<string, bool> SuppliedKeyStrategies
    {
        get
        {
            var data = new TheoryData<string, bool>();

            foreach (var target in ProviderTarget
                .Selected()
                .Where(target => !target.IsSqlServer))
            {
                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    /// <summary>Gets native targets and both complete initial-view representations.</summary>
    public static TheoryData<string, bool> Strategies
    {
        get
        {
            var data = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

    private static GraphQueryOptions Options(
        bool databaseStaging
    ) => new()
    {
        Algorithms = new GraphAlgorithmOptions
        {
            MutationComparison = new GraphMutationComparisonOptions
            {
                InputCapture = databaseStaging
                    ? GraphInputCaptureStrategy.DatabaseStaging
                    : GraphInputCaptureStrategy.AdaptiveDirect,
            },
        },
    };

    private static async Task<long> InputTablesAsync(
        DbContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        // WHY: Every test session holds exclusive catalog locks on its own temporary tables until its transaction ends;
        // a locking scan of tempdb.sys.tables then waits on parallel sessions doing the same and deadlocks (captured on
        // SQL Server 2025). NOLOCK reads the catalog without those waits; the session filter keeps the count exact.
        command.CommandText = true switch
        {
            _ when target.IsSqlite =>
                "SELECT COUNT(*) FROM sqlite_temp_master WHERE type = 'table' AND name LIKE 'dg_input_%'",
            _ when target.IsPostgres => """
            SELECT COUNT(*)
            FROM pg_catalog.pg_class
            WHERE relnamespace = pg_my_temp_schema() AND relname LIKE 'dg_input_%'
            """,
            _ => """
                SELECT COUNT_BIG(*)
                FROM tempdb.sys.tables AS t WITH (NOLOCK)
                WHERE t.name LIKE '#dg_input_%' AND EXISTS (SELECT 1
                FROM sys.dm_tran_locks AS l
                WHERE l.request_session_id = @@SPID AND l.resource_database_id = DB_ID('tempdb')
                AND l.resource_associated_entity_id = t.object_id)
                """,
        };

        var count = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt64(count, CultureInfo.InvariantCulture);
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IReadOnlyList<T> rows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: Read the caller-owned indexed rows in order, retaining cancellation checks at each yield.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            await Task.CompletedTask;

            cancellationToken.ThrowIfCancellationRequested();

            yield return rows[index];
        }
    }

    private sealed class FailingDisposalSource : IEnumerable<EdgeInput<long>>
    {
        private readonly Exception _failure;

        public FailingDisposalSource(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int Disposals { get; private set; }
        public IEnumerator<EdgeInput<long>> GetEnumerator() => new Cursor(this, _failure);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Cursor : IEnumerator<EdgeInput<long>>
        {
            private readonly Exception _failure;
            private readonly FailingDisposalSource _owner;

            private int _position;

            public Cursor(
                FailingDisposalSource owner,
                Exception failure
            )
            {
                _owner = owner;
                _failure = failure;
            }

            public EdgeInput<long> Current => new(1L, 2L);
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++_position <= 2;
            public void Reset() => throw new NotSupportedException();

            public void Dispose()
            {
                _owner.Disposals++;

                throw _failure;
            }
        }
    }
}
