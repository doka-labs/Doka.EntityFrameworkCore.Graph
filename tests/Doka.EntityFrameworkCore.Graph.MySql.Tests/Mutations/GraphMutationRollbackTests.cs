namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real original DML failures through the completed shared native rollback boundary.</summary>
public sealed partial class GraphMutationRollbackTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphMutationRollbackTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets independent actual insert and delete effects on every selected native profile.</summary>
    public static TheoryData<string, bool> OriginalEffects
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Fails once after native DML returned its actual affected count, never before dispatch.</summary>
    private sealed class AfterOriginalEffect : DbCommandInterceptor
    {
        private readonly Action _fail;
        private readonly bool _remove;

        public AfterOriginalEffect(
            bool remove,
            Action fail
        )
        {
            _remove = remove;
            _fail = fail;
        }

        internal bool Armed { get; set; }
        internal int ObservedEffects { get; private set; }
        internal int LastAffected { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            var prefix = _remove
                ? "DELETE FROM `NativeEdges`"
                : "INSERT INTO `NativeEdges`";

            if (Armed
                && ObservedEffects == 0
                && command.CommandText.StartsWith(prefix, StringComparison.Ordinal))
            {
                ObservedEffects++;
                LastAffected = result;
                _fail();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Supplies a hostile affected count without dispatching the targeted native original command.</summary>
    private sealed class SuppressOriginalEffect : DbCommandInterceptor
    {
        private readonly bool _remove;

        public SuppressOriginalEffect(
            bool remove
        )
        {
            _remove = remove;
        }

        internal int SuppressedEffects { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            var prefix = _remove
                ? "DELETE FROM `NativeEdges`"
                : "INSERT INTO `NativeEdges`";

            if (command.CommandText.StartsWith(prefix, StringComparison.Ordinal))
            {
                SuppressedEffects++;

                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            return ValueTask.FromResult(result);
        }
    }
}
