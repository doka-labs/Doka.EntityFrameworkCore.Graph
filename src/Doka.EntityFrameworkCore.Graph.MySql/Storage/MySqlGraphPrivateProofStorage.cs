namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Qualifies installed private proof metadata under an actual acquired native range.</summary>
internal static partial class MySqlGraphPrivateProofStorage
{
    /// <summary>Qualifies existing storage and transfers its owned fresh column domains to the caller.</summary>
    /// <remarks>The caller disposes the domains after their last relation use, before releasing the range.</remarks>
    internal static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> RequireAsync(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding expected,
        MySqlGraphPhysicalSource.Range heldRange,
        CancellationToken cancellationToken
    )
    {
        heldRange.RequireCurrent(frame);
        definition.ValidateReferenceAddress();

        if (!ReferenceEquals(frame.Binding, definition))
        {
            frame.RequireHostBinding(definition);
        }

        if (!ReferenceEquals(definition.Context, frame.Lease.Context)
            || !ReferenceEquals(expected.Source.Metadata, heldRange.Table.Metadata)
            || !ReferenceEquals(expected.Source.Metadata.Model, definition.Context.Model))
        {
            throw Unsupported("Private storage qualification requires its actual definition, model and held range.");
        }

        var bound = GraphPrivateProofSchema.Bind(definition.Descriptor, expected.Owner);

        if (!ReferenceEquals(bound.Source.Metadata, expected.Source.Metadata)
            || !bound.Address.SequenceEqual(expected.Address)
            || !bound.Components.SequenceEqual(expected.Components))
        {
            throw Unsupported("The private storage request differs from its actual shared schema address.");
        }

        using var observation = frame.BeginNativeMetadataObservation(
            heldRange,
            expected.Source.Metadata,
            cancellationToken);

        var pass = new Observation(frame, observation, definition, expected, heldRange);
        MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;
        Exception? failure = null;

        try
        {
            await pass
                .RequireAsync(cancellationToken)
                .ConfigureAwait(false);

            heldRange.RequireCurrent(frame);
            frame.Validate(cancellationToken);
            columns = pass.TakeColumns();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = pass.Release(failure);

        if (failure is not null)
        {
            var cleanup = GraphReadCleanup.Capture(columns, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? failure
                    : MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup));
        }

        return columns
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The private qualifier did not retain its actual installed native column domains.");
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
