namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns an affected owner's closed feature write set; it never opens another mutation boundary.</summary>
internal sealed partial class MySqlGraphTemporalWritePlan : IDisposable
{
    private readonly List<Effect> _effects = [];
    private readonly MySqlGraphWriteProtection _protection;
    private long _retained;

    private MySqlGraphTemporalWritePlan(
        MySqlGraphWriteProtection protection
    )
    {
        _protection = protection;
    }

    internal bool Changed => _effects.Count != 0;

    public void Dispose()
    {
        _effects.Clear();
        _protection.Frame.Execution.Release(_retained);
        _retained = 0;
    }

    internal static async ValueTask<MySqlGraphTemporalWritePlan> CreateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet? windows,
        string? durationName,
        GraphDurationProfile? profile,
        TimeSpan? constant,
        CancellationToken cancellationToken
    )
    {
        var plan = new MySqlGraphTemporalWritePlan(protection);

        try
        {
            using var borrowed = protection.BorrowVersionScope();
            using var features = new MySqlGraphFeatureSource(borrowed);
            using var current = protection.OpenFeatureOwner(borrowed, owner);
            using var page = await current
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count != 1)
            {
                throw Invalid("The addressed feature owner is no longer one actual persisted row.");
            }

            if (durationName is null)
            {
                await plan
                    .AvailabilityAsync(features, page, operation, windows!, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await plan
                    .DurationAsync(features, page, durationName, profile, constant, cancellationToken)
                    .ConfigureAwait(false);
            }

            return plan;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(plan, primary));

            throw;
        }
    }

    private static void Put(
        Dictionary<IProperty, object?> values,
        GraphRoleDescriptor role,
        object? value
    ) => GraphTemporalWriteValues.Put(values, role, value);

    private GraphMutationValues.Claims Claims(
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var claims = new GraphMutationValues.Claims(_protection.Frame.Execution);

        try
        {
            foreach (var pair in values)
            {
                claims.Add(pair.Key, pair.Value);
            }

            return claims;
        }
        catch
        {
            claims.Dispose();

            throw;
        }
    }

    private void Add(
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?>? before,
        IReadOnlyDictionary<IProperty, object?>? after
    )
    {
        if (before is not null
            && after is not null
            && after.Keys.Any(property => property.IsPrimaryKey()
                || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save))
        {
            throw Unsupported("A temporal update cannot change an identity or a nonwritable destination.");
        }

        if (before is null
            && after is not null)
        {
            after = GraphMutationValues.CreationValues(source, after, null);
        }

        var count = checked(1L + (before?.Count ?? 0) + (after?.Count ?? 0));
        _protection.Frame.Execution.Retain(count);
        _retained = checked(_retained + count);
        _effects.Add(
            new Effect(
                source,
                before?.ToDictionary(
                    pair => pair.Key,
                    pair =>
                        MySqlGraphProjection.Snapshot(pair.Key, pair.Value)),
                after?.ToDictionary(
                    pair => pair.Key,
                    pair =>
                        MySqlGraphProjection.Snapshot(pair.Key, pair.Value))));
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => MySqlGraphTemporalWriter.Invalid(message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record Effect(
        GraphSourceDescriptor Source,
        Dictionary<IProperty, object?>? Before,
        Dictionary<IProperty, object?>? After
    );
}
