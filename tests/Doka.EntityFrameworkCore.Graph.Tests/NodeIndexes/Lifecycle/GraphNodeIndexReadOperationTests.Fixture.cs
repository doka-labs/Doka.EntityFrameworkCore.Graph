namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexReadOperationTests
{
    private sealed class Probe : IDisposable
    {
        private readonly MappingContext _context;
        private readonly OfflineModelFixture _fixture = new();

        internal Probe(
            CancellationToken cancellationToken
        )
        {
            _context = _fixture.Create(MappingDefinitions.ConfigureBasic);
            Binding = GraphBinding.Create(_context, typeof(BasicGraph));
            Execution = new GraphExecutionScope(
                new GraphQueryOptions { MaxRetainedSearchStates = 64 },
                cancellationToken);

            Session = new Session(Execution, _context, Trace, cancellationToken);
            Cursor = new Cursor(Trace, cancellationToken);
            Platform = new Platform(Session, Trace);
        }

        internal List<string> Trace { get; } = [];
        internal GraphBinding Binding { get; }
        internal GraphExecutionScope Execution { get; }
        internal Session Session { get; }
        internal Cursor Cursor { get; }
        internal Platform Platform { get; }

        public void Dispose()
        {
            _context.Dispose();
            _fixture.Dispose();
        }

        internal IAsyncEnumerable<int> Read(
            CancellationToken cancellationToken
        ) => GraphNodeIndexReadOperation.ReadAsync(
            Binding,
            Platform,
            Execution,
            (_, _) => Cursor,
            cancellationToken);
    }

    private sealed class Platform : GraphRelationalReadPlatform
    {
        private readonly Session _session;
        private readonly List<string> _trace;

        internal Platform(
            Session session,
            List<string> trace
        )
        {
            _session = session;
            _trace = trace;
        }

        internal override GraphRelationalWorkspaceDialect WorkspaceDialect
            => SqliteGraphReadPlatform.Instance.WorkspaceDialect;

        internal override ValueTask<GraphRelationalReadSession> OpenSessionAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            _trace.Add("open");
            Assert.Same(_session.Context, binding.Context);
            Assert.Same(_session.Execution, execution);

            return ValueTask.FromResult<GraphRelationalReadSession>(_session);
        }

        internal override IQueryable SeekAfter(
            DbContext context,
            IQueryable root,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> locator,
            IReadOnlyList<object?> last
        ) => root;

        internal override IEqualityComparer<T> CanonicalComparer<T>(
            GraphKeyDescriptor key
        ) => EqualityComparer<T>.Default;
    }

    private sealed class Session : GraphRelationalReadSession
    {
        private readonly CancellationToken _operationCancellation;
        private readonly List<string> _trace;

        internal Session(
            GraphExecutionScope execution,
            DbContext context,
            List<string> trace,
            CancellationToken cancellationToken
        )
        {
            Execution = execution;
            Context = context;
            _trace = trace;
            _operationCancellation = cancellationToken;
        }

        internal Exception? DisposeFailure { get; set; }
        internal bool CancellationObservedDuringCleanup { get; private set; }
        internal override DbContext Context { get; }
        internal override GraphExecutionScope Execution { get; }

        internal override void Validate(
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => execution.Checkpoint(cancellationToken);

        internal override void ValidateCleanup(
            CancellationToken cancellationToken
        ) => cancellationToken.ThrowIfCancellationRequested();

        internal override ValueTask<GraphNativeValueFacts> QualifyWorkspaceCoordinateAsync(
            GraphModelDescriptor definition,
            GraphKeyComponentDescriptor component,
            CancellationToken cancellationToken,
            IProperty? installedColumn = null
        ) => ValueTask.FromException<GraphNativeValueFacts>(new NotSupportedException());

        internal override ValueTask RequireReadViewAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        ) => ValueTask.CompletedTask;

        public override ValueTask DisposeAsync()
        {
            _trace.Add("session");
            CancellationObservedDuringCleanup = _operationCancellation.IsCancellationRequested;

            return DisposeFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }
    }

    private sealed class Cursor : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        private readonly CancellationToken _operationCancellation;
        private readonly List<string> _trace;
        private bool _returned;

        internal Cursor(
            List<string> trace,
            CancellationToken cancellationToken
        )
        {
            _trace = trace;
            _operationCancellation = cancellationToken;
        }

        internal Exception? MoveFailure { get; set; }
        internal Exception? CurrentFailure { get; set; }
        internal Exception? EnumerationFailure { get; set; }
        internal Exception? DisposeFailure { get; set; }
        internal bool CancellationObservedDuringCleanup { get; private set; }
        internal CancellationToken EnumerationToken { get; private set; }

        public IAsyncEnumerator<int> GetAsyncEnumerator(
            CancellationToken cancellationToken
        )
        {
            if (EnumerationFailure is { } failure)
            {
                throw failure;
            }

            EnumerationToken = cancellationToken;

            return this;
        }

        public int Current => CurrentFailure is { } failure
            ? throw failure
            : 7;

        public ValueTask<bool> MoveNextAsync()
        {
            if (MoveFailure is { } failure)
            {
                return ValueTask.FromException<bool>(failure);
            }

            var hasValue = !_returned;
            _returned = true;

            return ValueTask.FromResult(hasValue);
        }

        public ValueTask DisposeAsync()
        {
            _trace.Add("cursor");
            CancellationObservedDuringCleanup = _operationCancellation.IsCancellationRequested;

            return DisposeFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }
    }
}
