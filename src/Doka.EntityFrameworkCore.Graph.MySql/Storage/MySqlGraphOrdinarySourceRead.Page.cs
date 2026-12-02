namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphOrdinarySourceRead
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns a completed native sidecar independently of its consumed query and reader buffers.</summary>
    internal sealed partial class Page : IDisposable
    {
        private readonly GraphModelDescriptor _definition;
        private readonly MySqlGraphNativeReadDependency _dependency;
        private readonly int[] _locatorOrdinals;
        private readonly List<object?[]>? _modelRows;
        private readonly IReadOnlyList<MySqlGraphDirectQuery.ModelOrigin> _models;
        private readonly IReadOnlyList<MySqlGraphDirectQuery.Origin> _origins;
        private readonly IReadOnlyList<IProperty> _properties;
        private readonly List<object?[]> _rows = [];
        private readonly IReadOnlyList<int> _useOrdinals;
        private bool _disposed;
        private bool _modelRowsTaken;

        private Page(
            MySqlGraphDirectQuery query
        )
        {
            Frame = query.Frame;
            Source = query.Source;
            _definition = query.Definition;
            SourceColumns = query.SourceColumns;
            CurrentView = query.CurrentView;
            _origins = query.Origins;
            _properties = query.Properties;
            _useOrdinals = query.UseOrdinals;
            _models = query.Models;
            _dependency = query.Dependency;
            _modelRows = _models.Count == 0
                ? null
                : [];

            var locator = MySqlGraphSourceQuery.Locator(query.Source);
            _locatorOrdinals = new int[locator.Count];

            for (var index = 0; index < locator.Count; index++)
            {
                var use = -1;

                for (var position = 0; position < _properties.Count; position++)
                {
                    if (ReferenceEquals(_properties[position], locator[index]))
                    {
                        use = position;

                        break;
                    }
                }

                if (use < 0)
                {
                    throw Unqualified("The native page lost a complete actual locator property use.");
                }

                _locatorOrdinals[index] = _useOrdinals[use];
            }

            Capacity = query.Maximum;
        }

        private Page(
            MySqlGraphDirectQuery query,
            MySqlGraphObservedRelation relation,
            MySqlGraphNativeColumnFacts.StageDomains domains
        ) : this(query)
        {
            ObservedRelation = relation;
            StageDomains = domains;
        }

        internal int Count => _rows.Count;
        internal int Capacity { get; }
        internal MySqlGraphMutationScope Frame { get; }

        internal GraphSourceDescriptor Source { get; }

        internal MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns { get; }

        internal MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? CurrentView { get; }

        internal MySqlGraphObservedRelation? ObservedRelation { get; }

        internal MySqlGraphNativeColumnFacts.StageDomains? StageDomains { get; }

        internal MySqlGraphNativeReadDependency Dependency => _dependency;

        /// <summary>Clears native values and returns exactly this completed page's reservations.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var count = _rows.Count;

            for (var index = 0; index < count; index++)
            {
                Array.Clear(_rows[index]);

                if (_modelRows is not null)
                {
                    Array.Clear(_modelRows[index]);
                }
            }

            _rows.Clear();
            _modelRows?.Clear();
            Frame.Execution.Release(count + 1L);
        }

        private static Page FromStage(
            MySqlGraphDirectQuery query
        )
        {
            var relation = query.ObservedRelation
                ?? throw Unqualified("The native stage requires its actual published copied population.");

            var domains = relation.Domains;
            RequireStageFields(query.Frame, query.Definition, query.Source, query.Properties, relation, domains);

            if (query.StageSequence is null
                || query.Models.Count != 0
                || query.CurrentView is not null)
            {
                throw Unqualified("The observed stage cannot substitute an ordinary current-source owner.");
            }

            // WHY: Source properties are semantic tags. Actual lineage is this owned stage and copied-field proof.
            return new Page(query, relation, domains);
        }

        private static void AcquireRow(
            MySqlGraphDirectQuery query
        )
        {
            if (query.Maximum == 0)
            {
                throw query.Frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            query.Frame.Execution.AcquireTransition();
        }

        private static Page CreatePage(
            MySqlGraphDirectQuery query
        )
        {
            var frame = query.Frame;
            frame.Execution.Retain(1);

            try
            {
                return query.ObservedRelation is null
                    ? new Page(query)
                    : FromStage(query);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        1,
                        primary));

                throw;
            }
        }

        /// <summary>Transfers the model view of these same logical rows without another reservation.</summary>
        internal MySqlGraphRows<object?[]> TakeModelRows() => MySqlGraphRows<object?[]>.FromNativePage(this);
    }
}
