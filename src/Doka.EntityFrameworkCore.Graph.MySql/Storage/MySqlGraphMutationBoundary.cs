namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Collects raw evidence for the one outer boundary that publishes failure metadata after cleanup.</summary>
/// <remarks>
/// These mutable operation-local facts make no host-usability promise. In particular an inactive entry
/// transaction, a native error number or a successful connection close alone cannot prove a rollback.
/// </remarks>
internal sealed class MySqlGraphMutationBoundary : GraphRelationalMutationBoundary, IMySqlGraphLeaseFailureSink
{
    private bool _claimed;
    private bool _effectsMayHaveDispatched;
    private bool _markerCreationAttempted;
    private bool _markerEstablished;
    private MySqlGraphMutationScope? _scope;

    /// <summary>
    /// Gets the most recent qualified forward ADO failure, separately from primary exception ownership.
    /// </summary>
    internal MySqlGraphNativeCommandFailure? NativeCommandFailure { get; private set; }

    /// <summary>Gets whether opening returned an owned shared native lease.</summary>
    internal bool LeaseAcquired { get; set; }

    /// <summary>Gets whether a genuine completed native InnoDB protection read established participation.</summary>
    internal bool ProtectionEstablished { get; private set; }

    /// <summary>Gets whether creation was attempted, including suppressed or ambiguously failed calls.</summary>
    internal override bool MarkerCreationAttempted => _markerCreationAttempted;

    /// <summary>Gets actual native-read and successful-marker provenance, independently of health samples.</summary>
    internal override bool HasQualifiedRollbackMarker => ProtectionEstablished && _markerEstablished && MarkerCreated;

    /// <summary>Gets sampled completion or compensation activity, or null without a reliable sample.</summary>
    internal bool? FinalTransactionActive { get; set; }

    /// <summary>Gets whether the final native transaction, rental, session and actual database matched.</summary>
    internal bool FinalIdentityVerified { get; set; }

    /// <summary>Gets whether a failed unit may have dispatched effects, independently of later restoration.</summary>
    internal override bool EffectsMayHaveDispatched => _effectsMayHaveDispatched;

    void IMySqlGraphLeaseFailureSink.RecordLeaseCleanup(
        Exception cleanup
    ) => RecordCleanup(cleanup);

    /// <summary>Retains actual execution-origin evidence; cleanup commands never call this producer.</summary>
    internal void RecordNativeCommandFailure(
        MySqlGraphNativeCommandFailure failure
    ) => NativeCommandFailure = failure;

    /// <summary>Binds effect admission to this actual scope without creating a second mutation owner.</summary>
    internal void BindScope(
        MySqlGraphMutationScope scope
    )
    {
        if (!_claimed
            || _scope is not null)
        {
            throw new InvalidOperationException("The native boundary requires exactly one claimed scope.");
        }

        _scope = scope;
    }

    /// <summary>Requires the shared producer-established effect boundary when attached to a real scope.</summary>
    private void RequireEffectBoundary() => _scope?.RequireEffectBoundary();

    /// <summary>Consumes the sealed actual reader before any marker or possible effect is dispatched.</summary>
    internal void EstablishProtection(
        MySqlGraphMutationScope scope,
        MySqlGraphNativeProtectionRead read
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || EffectsMayHaveDispatched
            || MarkerCreationAttempted)
        {
            throw new InvalidOperationException("The original protection boundary is no longer establishable.");
        }

        read.Consume(scope);
        ProtectionEstablished = true;
    }

    /// <summary>Records the attempt before Host marker callbacks or native savepoint work can run.</summary>
    internal void BeginMarkerCreation(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ProtectionEstablished
            || MarkerCreationAttempted
            || EffectsMayHaveDispatched)
        {
            throw new InvalidOperationException("The actual native marker cannot be established at this boundary.");
        }

        _markerCreationAttempted = true;
    }

    /// <summary>Retains completion only after the actual marker call's final aggregate observation.</summary>
    internal void EstablishMarker(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ProtectionEstablished
            || !MarkerCreationAttempted
            || EffectsMayHaveDispatched)
        {
            throw new InvalidOperationException("The native marker completion belongs to another boundary.");
        }

        MarkerCreated = true;
        _markerEstablished = true;
    }

    /// <summary>Retains conservative effect history before a potentially writing producer dispatches.</summary>
    internal void RecordPossibleEffect()
    {
        RequireEffectBoundary();

        // WHY: Native work may execute and then fail before a producer returns its handle. The outer
        // boundary survives that failure; rollback reconciliation must not erase this dispatch history.
        _effectsMayHaveDispatched = true;
    }

    /// <inheritdoc />
    internal override void BeforePrivateEffect() => RecordPossibleEffect();

    /// <summary>Rejects accidental reuse of evidence from a different logical unit, including failed opening.</summary>
    internal void Claim()
    {
        if (_claimed)
        {
            throw new InvalidOperationException("The native mutation facts already belong to a boundary.");
        }

        _claimed = true;
    }
}
