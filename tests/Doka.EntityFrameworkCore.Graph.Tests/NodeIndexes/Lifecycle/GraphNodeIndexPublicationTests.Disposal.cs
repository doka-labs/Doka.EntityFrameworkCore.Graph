namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexPublicationTests
{
    /// <summary>Restores fixed process publication after the native read lease fails during disposal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshAsync_Fixed_RefreshLateSessionDisposalRestoresCacheAndInvalidatesReaders(
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(ordered, true, cancellationToken);
        var before = fixture.Slot.Generation;
        fixture.Context.FaultBinding = fixture.Binding;
        fixture.Context.FailReadDisposal = true;
        var graph = fixture
            .Context
            .Graph<PublicationGraph>()
            .InGraph(1);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (ordered)
            {
                await graph
                    .OrderedIndex<long>("ordered")
                    .RefreshAsync(cancellationToken);
            }
            else
            {
                await graph
                    .KdIndex("spatial")
                    .RefreshAsync(cancellationToken);
            }
        });

        var rejected = await Record.ExceptionAsync(() => ReadAsync(
            fixture.Context.FailedPublication ?? throw new InvalidOperationException("No publication was captured."),
            cancellationToken));

        var oldCount = await ReadAsync(before!, cancellationToken);

        // Assert
        Assert.Equal(
            "Injected read-session disposal failure.",
            Assert.IsType<IOException>(failure)
                .Message);

        Assert.NotNull(fixture.Context.FailedPublication);
        Assert.NotSame(before, fixture.Context.FailedPublication);
        Assert.Same(before, fixture.Slot.Generation);
        Assert.Contains(
            "failed publication boundary",
            Assert.IsType<GraphQueryException>(rejected)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(2, oldCount);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DisposalExecutor : GraphRelationalEfQueryExecutor
    {
        public override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";
        protected override GraphRelationalReadPlatform ReadPlatform => DisposalPlatform.Shared;
    }

    private sealed class DisposalPlatform : GraphRelationalReadPlatform
    {
        internal static readonly DisposalPlatform Shared = new();

        internal override GraphRelationalWorkspaceDialect WorkspaceDialect
            => SqliteGraphReadPlatform.Instance.WorkspaceDialect;

        internal override async ValueTask<GraphRelationalReadSession> OpenSessionAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            var session = await SqliteGraphReadPlatform.Instance
                .OpenSessionAsync(binding, execution, cancellationToken);

            return new DisposalSession(session, (PublicationContext)binding.Context);
        }

        internal override IQueryable SeekAfter(
            DbContext context,
            IQueryable root,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> locator,
            IReadOnlyList<object?> last
        ) => SqliteGraphReadPlatform.Instance.SeekAfter(context, root, source, locator, last);

        internal override IEqualityComparer<T> CanonicalComparer<T>(
            GraphKeyDescriptor key
        ) => SqliteGraphReadPlatform.Instance.CanonicalComparer<T>(key);
    }

    private sealed class DisposalSession : GraphRelationalReadSession
    {
        private readonly PublicationContext _context;
        private readonly GraphRelationalReadSession _inner;

        internal DisposalSession(
            GraphRelationalReadSession inner,
            PublicationContext context
        )
        {
            _inner = inner;
            _context = context;
        }

        internal override DbContext Context => _inner.Context;
        internal override GraphExecutionScope Execution => _inner.Execution;

        internal override void Validate(
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.Validate(execution, cancellationToken);

        internal override void ValidateCleanup(
            CancellationToken cancellationToken
        ) => _inner.ValidateCleanup(cancellationToken);

        internal override ValueTask<GraphNativeValueFacts> QualifyWorkspaceCoordinateAsync(
            GraphModelDescriptor definition,
            GraphKeyComponentDescriptor component,
            CancellationToken cancellationToken,
            IProperty? installedColumn = null
        ) => _inner.QualifyWorkspaceCoordinateAsync(definition, component, cancellationToken, installedColumn);

        internal override ValueTask RequireReadViewAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        ) => _inner.RequireReadViewAsync(consumedEntities, cancellationToken);

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();

            if (_context.FailReadDisposal)
            {
                _context.FailReadDisposal = false;
                var binding = _context.FaultBinding
                    ?? throw new InvalidOperationException("The disposal probe has no index binding.");

                _context.FailedPublication = GraphNodeIndexProcessOwner<int, long>.Get(binding)
                    .Generation;

                throw new IOException("Injected read-session disposal failure.");
            }
        }
    }
}
