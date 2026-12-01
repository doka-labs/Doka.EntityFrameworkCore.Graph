namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    /// <summary>Supplies actual selected scalar values without entity materialization.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the native case-insensitive original identity.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the nullable effective cost input.</summary>
        public long? Cost { get; set; }

        /// <summary>Gets or sets the exact decimal input.</summary>
        public decimal? DecimalCost { get; set; }

        /// <summary>Gets or sets the distinct writable cost destination.</summary>
        public long WriteCost { get; set; }

        /// <summary>Gets or sets the direct duration read input.</summary>
        public long DurationTicks { get; set; }

        /// <summary>Gets or sets the stored inclusive bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the stored exclusive bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets explicit interval presence.</summary>
        public bool Present { get; set; }

        /// <summary>Gets or sets the explicitly selected traversal rule.</summary>
        public GraphEdgeAvailabilityRule Mode { get; set; }

        /// <summary>Gets or sets declared source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies narrow auxiliary windows with a native scoped owner.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class ValueWindow : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueWindow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual original owner spelling.</summary>
        public string Edge { get; set; } = string.Empty;

        /// <summary>Gets or sets a rule-local owner.</summary>
        public int Rule { get; set; }

        /// <summary>Gets or sets the stored inclusive bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the stored exclusive bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Supplies independent rule-local exception rows.</summary>
    public sealed class ValueExclusion : ValueWindow;

    /// <summary>Supplies finite raw duration sections.</summary>
    public class ValueSection : ValueWindow
    {
        /// <summary>Gets or sets the closed section form.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets the raw constant or affine basis.</summary>
        public TimeSpan Duration { get; set; }

        /// <summary>Gets or sets the stored UTC reference instant.</summary>
        public DateTime Origin { get; set; }

        /// <summary>Gets or sets the exact signed rate numerator.</summary>
        public long Change { get; set; }

        /// <summary>Gets or sets the positive exact rate denominator.</summary>
        public long Elapsed { get; set; }
    }

    /// <summary>Supplies another actual native duration source in the same named profile.</summary>
    public sealed class ValueOtherSection : ValueSection;

    /// <summary>Supplies stored inputs for structured UTC and calendar rules.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueRule : ValueWindow
    {
        /// <summary>Gets or sets the exact elapsed UTC period input.</summary>
        public long PeriodTicks { get; set; }

        /// <summary>Gets or sets the calendar interval input.</summary>
        public int Interval { get; set; }
    }

    /// <summary>Injects a real command-boundary failure after public execution has begun.</summary>
    private sealed class FeatureReadFailure : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public FeatureReadFailure(
            Exception failure
        )
        {
            _failure = failure;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("ValueEdges", StringComparison.Ordinal))
            {
                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
