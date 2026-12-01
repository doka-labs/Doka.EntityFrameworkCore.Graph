namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Composes protected selected values with the existing Core semantic authorities.</summary>
/// <remarks>
/// Issue units are one scalar role or single interval per owner, one original window or recurrence
/// row, and one complete duration profile per owner and named role. A malformed profile still reads
/// every selected section. Finding retention never bounds inspection or exact detected issue counts.
/// </remarks>
internal static partial class MySqlGraphConfiguredValueValidation
{
    /// <summary>Completes every configured value group without writing or creating a proof baseline.</summary>
    internal static async Task InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphAdjacencyValidation.Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        using var pass = new Pass(
            scope,
            (page, ordinal, kind, message) => collector.Add(
                GraphValidationCode.ConfiguredValues,
                message,
                collector.Target(page, ordinal, kind)));

        Exception? failure = null;

        try
        {
            await pass
                .InspectAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(pass.Release(failure));
    }

    /// <summary>Validates only one actual persisted owner and all its independent feature contributions.</summary>
    internal static async Task ValidateOriginalAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        if (!MySqlGraphFeatureSource.HasValues(original.Source)
            && protection.Descriptor.Sources.All(source =>
                !StringComparer.Ordinal.Equals(source.OwnerPath, original.Source.Path)))
        {
            return;
        }

        using var borrowed = protection.BorrowVersionScope();
        using var current = protection.OpenFeatureOwner(borrowed, original);
        using var page = await current
            .ReadAsync(2, cancellationToken)
            .ConfigureAwait(false);

        if (page is null)
        {
            return;
        }

        if (page.Count != 1)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "One actual feature owner resolved to several physical rows.");
        }

        using var pass = new Pass(borrowed, null);
        var features = new MySqlGraphFeatureSource(borrowed);
        Exception? failure = null;

        try
        {
            var roles = page
                .Source
                .Roles
                .Where(Pass.IsScalar)
                .ToArray();

            using var values = await features
                .ProjectAsync(page, roles, cancellationToken)
                .ConfigureAwait(false);

            await pass
                .InspectOwnerAsync(page, 0, roles, values[0], cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = features.Release(failure);
        GraphReadCleanup.Throw(pass.Release(failure));
    }

    /// <summary>Tests exact affected-owner availability through Core's canonical finite/recurring union.</summary>
    internal static async ValueTask<bool> AvailabilityRelationAsync(
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphWindowSet input,
        bool covers,
        CancellationToken cancellationToken
    )
    {
        using var pass = new Pass(owner.Owner, null);
        Exception? failure = null;
        var result = false;

        try
        {
            result = await pass
                .EvaluateAvailabilityRelationAsync(owner, input, covers, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(pass.Release(failure));

        return result;
    }

    /// <summary>Retains the selected owner's raw and canonical availability until its profiles finish.</summary>
    private sealed class Availability : IDisposable
    {
        private readonly List<GraphRetainedValueBuffer<GraphTimeWindow>> _exceptions = [];
        private readonly GraphExecutionScope _execution;

        internal Availability(
            GraphExecutionScope execution
        )
        {
            _execution = execution;
            Windows = new GraphRetainedValueBuffer<GraphTimeWindow>(execution, 4);

            try
            {
                Recurrences = new GraphRetainedValueBuffer<GraphRelationalFeatureDecoding.PreparedRecurrence>(
                    execution,
                    2);
            }
            catch
            {
                Windows.Dispose();

                throw;
            }
        }

        internal GraphRetainedValueBuffer<GraphTimeWindow> Windows { get; }
        internal GraphRetainedValueBuffer<GraphRelationalFeatureDecoding.PreparedRecurrence> Recurrences { get; }
        internal bool Valid { get; set; } = true;
        internal bool Multiple { get; set; }

        public void Dispose()
        {
            Windows.Dispose();
            Recurrences.Dispose();

            // WHY: Dispose each retained exception owner in its stored cleanup order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _exceptions.Count; index++)
            {
                _exceptions[index]
                    .Dispose();
            }

            _exceptions.Clear();
        }

        internal GraphRetainedValueBuffer<GraphTimeWindow> NewExceptions()
        {
            var windows = new GraphRetainedValueBuffer<GraphTimeWindow>(_execution, 4);
            _exceptions.Add(windows);

            return windows;
        }
    }
}
