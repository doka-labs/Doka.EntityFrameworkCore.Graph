namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    /// <summary>Retains separate B/C proof values and participation consumed in the ordinary B statement.</summary>
    internal sealed class DomainWitness
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _currentVersion;
        private readonly MySqlGraphMutationScope _frame;

        private readonly IProperty _incarnationProperty;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _snapshotIncarnation;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly IReadOnlyList<bool> _snapshotParticipation;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly object? _snapshotVersion;
        private readonly IProperty _versionProperty;
        private bool _released;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal DomainWitness(
            MySqlGraphMutationScope frame,
            DomainRequest request,
            IProperty versionProperty,
            IProperty incarnationProperty,
            object?[] baseline,
            MySqlGraphHostProofStore.CurrentComponent version
        )
        {
            _frame = frame;
            Request = request;
            _versionProperty = versionProperty;
            _incarnationProperty = incarnationProperty;
            _snapshotVersion = Snapshot(versionProperty, baseline[0]);
            _snapshotIncarnation = Snapshot(incarnationProperty, baseline[1]);
            _currentVersion = Snapshot(versionProperty, version.Value);
            var participation = new bool[request.Addresses.Count];

            for (var index = 0; index < participation.Length; index++)
            {
                participation[index] = baseline[index + 3] is true;
            }

            _snapshotParticipation = Array.AsReadOnly(participation);
        }

        internal DomainRequest Request { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? SnapshotVersion => Read(_versionProperty, _snapshotVersion);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? SnapshotIncarnation => Read(_incarnationProperty, _snapshotIncarnation);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? CurrentVersion => Read(_versionProperty, _currentVersion);

        internal IReadOnlyList<bool> SnapshotParticipation
        {
            get
            {
                Validate();

                return _snapshotParticipation;
            }
        }

        internal void Release() => _released = true;

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private object? Read(
            IProperty property,
            object? value
        )
        {
            Validate();

            return Snapshot(property, value);
        }

        private void Validate()
        {
            ObjectDisposedException.ThrowIf(_released, this);
            _frame.Validate(_frame.Execution.CancellationToken);
        }
    }
}
