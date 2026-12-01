namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    /// <summary>Uses the real EF pool's reset protocol with the selected proof model.</summary>
    public sealed class PoolEpochContext : DbContext
    {
        public PoolEpochContext(
            DbContextOptions<PoolEpochContext> options
        )
            : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Pauses an actual child rental-model read between validation and loan publication.</summary>
    public sealed class ModelReadBarrierContext : DbContext
    {
        public ModelReadBarrierContext(
            DbContextOptions<ModelReadBarrierContext> options
        )
            : base(options) { }

        internal Action? BeforeModelRead { get; set; }

        /// <inheritdoc />
        public override IModel Model
        {
            get
            {
                BeforeModelRead?.Invoke();

                return base.Model;
            }
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => ConfigureSelected(modelBuilder);
    }

    /// <summary>Awaits a compatible-context command fault before the outer Graph command dispatches.</summary>
    private sealed class ReenteringHostFault : DbCommandInterceptor
    {
        internal const string GraphInsert = "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)";
        private bool _entered;
        internal DbContext? Other { get; set; }
        internal Exception? Swallowed { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_entered
                && command.CommandText == GraphInsert
                && Other is { } other)
            {
                _entered = true;

                try
                {
                    await other.Database.ExecuteSqlRawAsync(
                        "SELECT `MissingEpochColumn` FROM `NativeGraphs`",
                        cancellationToken);
                }
                catch (Exception failure)
                {
                    Swallowed = failure;
                }
            }

            return result;
        }
    }
}
