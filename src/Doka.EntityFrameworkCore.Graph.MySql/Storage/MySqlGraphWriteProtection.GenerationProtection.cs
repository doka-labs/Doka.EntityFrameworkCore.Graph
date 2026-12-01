namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns retained generations, decoder/header evidence and online receipts for one protected
    /// operation.</summary>
    /// <remarks>Native IO borrows the operation's existing frame; this owner never releases Host locks or source
    /// rows.</remarks>
    internal sealed partial class GenerationProtection
    {
        private readonly List<GenerationObservation>? _generationObservations;
        private readonly List<ulong> _generations = [];
        private readonly MySqlGraphWriteProtection _owner;
        private HeaderObservation? _headerObservation;
        private bool _onlineCleanup;
        private bool _onlineTarget;
        private List<ulong>? _retiringOnlineGenerations;

        internal GenerationProtection(
            MySqlGraphWriteProtection owner
        )
        {
            _owner = owner;
            _generationObservations = owner._acquisitionKind is AcquisitionKind.Inspection
                or AcquisitionKind.Rebuild
                or AcquisitionKind.Online
                ? []
                : null;
        }

        /// <summary>Gets the compatible retained identities in the native primary-index scan order.</summary>
        internal IReadOnlyList<ulong> Generations => _generations;

        /// <summary>Gets the locked header's active identity, separately from retained generations.</summary>
        internal ulong? ActiveGeneration { get; private set; }

        /// <summary>Gets this operation's actual target, which remains unactivated until validation.</summary>
        internal ulong? TargetGeneration { get; private set; }

        /// <summary>Gets whether rollback would remove an inserted header or target anchor.</summary>
        internal bool BootstrapChangedState { get; private set; }

        /// <summary>Gets the observed maintenance header without granting publication authority.</summary>
        internal HeaderObservation Header => _headerObservation ?? HeaderObservation.Missing;

        /// <summary>Gets retained shape/coverage observations, separately from usable generations.</summary>
        internal IReadOnlyList<GenerationObservation> ObservedGenerations => _generationObservations
            ?? (IReadOnlyList<GenerationObservation>)Array.Empty<GenerationObservation>();

        /// <summary>Gets obsolete generations for withdrawal only, never publication or coverage proof.</summary>
        internal IReadOnlyList<ulong> RetiringOnlineGenerations => _retiringOnlineGenerations
            ?? (IReadOnlyList<ulong>)Array.Empty<ulong>();

        /// <summary>Requires this operation's single generation authority and its still-current native frame.</summary>
        private void Validate()
        {
            _owner.Validate();

            // WHY: Separating generation state must not turn a second state holder into acquired authority.
            if (!ReferenceEquals(_owner._generationState, this))
            {
                throw new InvalidOperationException("The generation evidence does not belong to this operation.");
            }
        }

        /// <summary>Releases only owned reservation accounting and decoded client evidence.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            failure = MySqlGraphMutationCleanup.Release(
                _owner.Frame.Boundary,
                _owner.Frame.Execution,
                (long)_generations.Count
                + (_generationObservations?.Count ?? 0)
                + (_retiringOnlineGenerations?.Count ?? 0),
                failure);

            _generations.Clear();
            _generationObservations?.Clear();
            _retiringOnlineGenerations?.Clear();
            _headerObservation = null;

            return failure;
        }
    }
}
