namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns shared temporal mutation rules and their mapped scalar assignments.</summary>
internal static class GraphTemporalWriteValues
{
    /// <summary>Applies one explicit availability operation to the normalized coverage sets.</summary>

    // WHY: Native and portable writers share these semantic decisions before applying row effects.
    internal static GraphWindowSet CombineAvailability(
        GraphWindowSet before,
        GraphWindowSet input,
        GraphAvailabilityMutationOperation operation
    ) => operation switch
    {
        GraphAvailabilityMutationOperation.Replace => input,
        GraphAvailabilityMutationOperation.Extend => before.Union(input),
        GraphAvailabilityMutationOperation.Withdraw => before.Except(input),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    /// <summary>Compares normalized coverage in its existing window order.</summary>
    internal static bool SameAvailability(
        GraphWindowSet left,
        GraphWindowSet right
    ) => left.Windows.SequenceEqual(right.Windows);

    /// <summary>Compares each exact duration function and its domain without a projected copy.</summary>
    internal static bool EquivalentDuration(
        GraphDurationProfile left,
        GraphDurationProfile right
    )
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        // WHY: Corresponding section indices preserve exact domain/function pairing without allocating a projection.
        for (var index = 0; index < left.Count; index++)
        {
            if (left.GetWindow(index) != right.GetWindow(index)
                || left.PreparedSections[index].Function != right.PreparedSections[index].Function)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Preserves Host exceptions on deactivation and refuses deletion of their owning rule.</summary>
    internal static bool ShouldDeleteExceptionOnClear(
        bool graphOwned,

        // WHY: Clearing a recurrence must not delete Host-owned exceptions of its rule.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        bool deletingRule
    )
    {
        if (!graphOwned && deletingRule)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "Clearing the recurrence cannot delete independently owned Host exceptions.");
        }

        return graphOwned;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Writes one normalized duration section and the deterministic image of its inactive fields.</summary>
    /// <param name="values">Pending scalar assignments, updated through their mapped property snapshots.</param>
    /// <param name="source">The section source with explicitly mapped duration roles.</param>
    /// <param name="profile">The prepared exact duration profile.</param>
    /// <param name="index">The section to encode.</param>
    /// <param name="policy">The temporal normalization policy.</param>
    /// <param name="domain">An optional replacement domain; otherwise the section's original window.</param>
    internal static void AddSection(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor source,
        GraphDurationProfile profile,
        int index,
        GraphTimePolicy policy,
        GraphTimeWindow? domain = null
    )
    {
        ref readonly var section = ref profile.PreparedSections[index];
        var window = policy.NormalizeWindow(domain ?? section.Window);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.DurationStart), window.Start);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.DurationEnd), window.End);
        var function = section.Function;
        var constant = function.ChangeTicks == 0;
        Put(
            values,
            source.Roles.Single(role => role.Kind is GraphRoleKind.DurationKind),
            constant
                ? GraphDurationSectionKind.Constant
                : GraphDurationSectionKind.Linear);

        if (constant)
        {
            Put(
                values,
                source.Roles.Single(role => role.Kind is GraphRoleKind.DurationBase),
                TimeSpan.FromTicks(checked((long)function.Intercept)));

            // WHY: These explicitly mapped function fields are inactive for Constant. Their
            // deterministic constant image satisfies required columns without inventing Host payload.
            // WHY: Use indexed traversal of the role list to bind duration roles in their frozen source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                // WHY: Only these inactive function fields need placeholders; other mapped roles keep their values.
                object? inactive = role.Kind switch
                {
                    GraphRoleKind.DurationOrigin => DateTime.UnixEpoch,
                    GraphRoleKind.DurationChange => 0L,
                    GraphRoleKind.DurationElapsed => 1L,
                    _ => null,
                };

                if (inactive is not null)
                {
                    Put(values, role, inactive);
                }
            }

            return;
        }

        var (origin, duration) = GraphDurationEncoding.Reference(function, policy);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.DurationBase), duration);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.DurationOrigin), origin);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.DurationChange), function.ChangeTicks);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.DurationElapsed), function.ElapsedTicks);
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Snapshots one nullable-compatible mapped scalar into the pending assignments.</summary>
    /// <param name="values">Assignments indexed by actual mapped properties.</param>
    /// <param name="role">The destination role, which must select exactly one scalar property.</param>
    /// <param name="value">The model value to validate and snapshot through that property's mapping contract.</param>
    internal static void Put(
        Dictionary<IProperty, object?> values,
        GraphRoleDescriptor role,
        object? value
    )
    {
        if (role.Properties.Count != 1)
        {
            throw Unsupported("A temporal destination requires one explicitly mapped scalar property.");
        }

        var property = role.Properties[0].Metadata;

        if (value is null
            && !property.IsNullable)
        {
            throw Unsupported("The temporal destination is not writable under its declared mapped contract.");
        }

        values[property] = GraphRelationalProjection.Snapshot(property, value);
    }

    /// <summary>Requires replacement to preserve every independently owned exact duration function.</summary>
    internal static void RequireIndependent(
        GraphDurationProfile replacement,
        GraphDurationProfile independent,
        GraphExecutionScope execution
    )
    {
        // WHY: Both profiles are ordered; one monotone replacement cursor checks Host ranges without rescanning.
        var next = 0;

        for (var index = 0; index < independent.Count; index++)
        {
            var host = independent.PreparedSections[index];
            var prefix = host.Range.StartInclusive;

            while (next < replacement.Count
                && replacement.PreparedSections[next].Range.EndExclusive <= prefix)
            {
                execution.AcquireTransition();
                next++;
            }

            while (prefix < host.Range.EndExclusive)
            {
                execution.AcquireTransition();

                if (next >= replacement.Count
                    || replacement.PreparedSections[next].Range.StartInclusive > prefix
                    || replacement.PreparedSections[next].Function != host.Function)
                {
                    throw new GraphMutationRejectedException(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        "The requested duration profile would rewrite an independent Host contribution.");
                }

                var selected = replacement.PreparedSections[next];
                prefix = Math.Min(host.Range.EndExclusive, selected.Range.EndExclusive);

                if (selected.Range.EndExclusive <= prefix)
                {
                    next++;
                }
            }
        }
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
