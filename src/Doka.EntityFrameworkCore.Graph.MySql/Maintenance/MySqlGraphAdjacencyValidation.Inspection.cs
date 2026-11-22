namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    /// <summary>Owns the actual successful inspection and its checked candidate until disposal.</summary>
    internal sealed class Inspection<TGraphKey, TNodeKey, TEdgeKey> : IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly Collector<TGraphKey, TNodeKey, TEdgeKey> _collector;
        private readonly long _effectVersion;
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private bool _consumed;
        private bool _disposed;

        internal Inspection(
            Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey> report
        )
        {
            _collector = collector;
            _scope = scope;
            _effectVersion = scope.EffectVersion;
            Report = report;
        }

        internal GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey> Report { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _collector.Dispose();
        }

        internal void RequireCandidate(
            MySqlGraphWriteProtection.MaintenanceScope scope
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_consumed
                || !ReferenceEquals(scope, _scope)
                || _effectVersion != scope.EffectVersion
                || !Report.IsValid
                || (Report.ValidatedAreas & GraphValidationAreas.ConfiguredDerivedStructures) == 0)
            {
                throw Invalid("Activation requires this acquisition's complete successful candidate inspection.");
            }

            scope.Protection.Validate();
        }

        internal void ClaimCandidate(
            MySqlGraphWriteProtection.MaintenanceScope scope
        )
        {
            RequireCandidate(scope);
            _consumed = true;
        }
    }
}
