namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Decodes selected scalar layouts without acquiring IO authority or validating a journey attempt.</summary>
internal static class GraphRelationalFeatureDecoding
{
    /// <summary>Reconstructs stored UTC fields after the mapped converter has executed.</summary>
    internal static DateTime StoredUtc(
        DateTime value
    ) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    internal static DateTime? StoredUtc(
        DateTime? value
    ) => value is { } present
        ? StoredUtc(present)
        : null;

    private static GraphRecurrence StoredUtc(
        GraphRecurrence rule
    ) => rule switch
    {
        GraphRecurrence.UtcPeriodic periodic => periodic with
        {
            FirstWindow = new GraphTimeWindow(
                StoredUtc(periodic.FirstWindow.Start),
                StoredUtc(periodic.FirstWindow.End)),
            Bounds = StoredBounds(periodic.Bounds),
        },
        GraphRecurrence.Calendar calendar => calendar with
        {
            AnchorUtc = StoredUtc(calendar.AnchorUtc),
            Bounds = StoredBounds(calendar.Bounds),
        },
        _ => rule,
    };

    private static GraphRecurrenceBounds StoredBounds(
        GraphRecurrenceBounds bounds
    ) => bounds with
    {
        LastWindowStartUtc = StoredUtc(bounds.LastWindowStartUtc),
        AvailabilityEndUtc = StoredUtc(bounds.AvailabilityEndUtc),
    };

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static GraphTimeWindow DecodeWindow(
        object? start,
        object? end
    ) => new(StoredUtc((DateTime?)start), StoredUtc((DateTime?)end));

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Reconstructs one raw section; complete profile validation remains at its consumer's boundary.</summary>
    internal static GraphDurationSection DecodeSection(
        IReadOnlyList<GraphRoleDescriptor> roles,
        object?[] values
    )
    {
        var window = DecodeWindow(
            values[Find(roles, GraphRoleKind.DurationStart)],
            values[Find(roles, GraphRoleKind.DurationEnd)]);

        var duration = values[Find(roles, GraphRoleKind.DurationBase)] is TimeSpan present
            ? present
            : throw new GraphDurationException(GraphDurationFailureReason.InvalidSection);

        return values[Find(roles, GraphRoleKind.DurationKind)] switch
        {
            GraphDurationSectionKind.Constant => new GraphDurationSection.Constant(window, duration),
            GraphDurationSectionKind.Linear => DecodeAffine(roles, values, window, duration),
            _ => throw new GraphDurationException(GraphDurationFailureReason.InvalidSection),
        };
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static GraphDurationSection.Affine DecodeAffine(
        IReadOnlyList<GraphRoleDescriptor> roles,
        object?[] values,
        GraphTimeWindow window,
        TimeSpan duration
    )
    {
        var origin = Find(roles, GraphRoleKind.DurationOrigin);
        var change = Find(roles, GraphRoleKind.DurationChange);
        var elapsed = Find(roles, GraphRoleKind.DurationElapsed);

        if (origin < 0
            || change < 0
            || elapsed < 0
            || values[origin] is not DateTime utc
            || values[change] is not long numerator
            || values[elapsed] is not long denominator)
        {
            throw new GraphDurationException(GraphDurationFailureReason.InvalidRate);
        }

        return new GraphDurationSection.Affine(window, duration, StoredUtc(utc), numerator, denominator);
    }

    /// <summary>Projects actual native clear-field comparisons; a NULL rule alone never proves absence.</summary>
    internal static GraphRoleDescriptor RecurrenceClearTest(
        GraphSourceDescriptor source
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "recurrenceClear");
        var assignments = source
            .Roles
            .Where(role => role.Kind is GraphRoleKind.RecurrenceClear
                && (role.Flags & GraphRoleFlags.DeleteOnClear) == 0)
            .ToArray();

        Expression cleared = Expression.Constant(assignments.Length != 0);

        foreach (var role in assignments)
        {
            var property = role.Properties.Single();
            var expected = role.Constant
                ?? throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "An explicit recurrence clear assignment lost its mapped constant.");

            cleared = Expression.AndAlso(
                cleared,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(row, property),
                    Expression.Constant(expected.Value, expected.ValueType)));
        }

        return new GraphRoleDescriptor(
            GraphRoleKind.SourceFilter,
            assignments
                .SelectMany(role => role.Properties)
                .Distinct()
                .ToArray(),
            expression: Expression.Lambda(cleared, row),
            valueType: typeof(bool));
    }

    /// <summary>Delegates recurrence preparation to Core using an explicitly owned optional zone capture.</summary>
    internal static PreparedRecurrence PrepareRecurrence(
        GraphRecurrence? rule,
        GraphWindowSet exceptions,
        GraphTimePolicy policy,
        CalendarZoneSnapshot? zone
    )
    {
        var stored = rule is null
            ? null
            : StoredUtc(rule);

        return stored switch
        {
            GraphRecurrence.UtcPeriodic periodic => new PreparedRecurrence(
                GraphRecurrencePreparation.Prepare(periodic, policy),
                null,
                exceptions),

            // WHY: Host-supplied public records can contain runtime nulls despite their annotations;
            // these boundary checks must retain rejection before calendar preparation.
            GraphRecurrence.Calendar
                {
                    // WHY: Host-supplied records can carry a runtime null Pattern despite the annotation; reject it
                    // here.
                    // ReSharper disable once RedundantAlwaysMatchSubpattern
                    Pattern: not null,

                    // WHY: Host-supplied records can carry a runtime null Window despite the annotation; reject it
                    // here.
                    // ReSharper disable once RedundantAlwaysMatchSubpattern
                    Window: not null,

                    // WHY: Host-supplied records can carry a runtime null ClockResolution despite the annotation;
                    // reject it here.
                    // ReSharper disable once RedundantAlwaysMatchSubpattern
                    ClockResolution: not null,
                    TimeZoneId.Length: > 0,
                } calendar when zone is not null
                => new PreparedRecurrence(
                    null,
                    CalendarRecurrencePreparation.Prepare(calendar, zone, policy),
                    exceptions),
            _ => throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.UnsupportedRule,
                "A selected recurrence has no supported complete structured form.",
                "rule"),
        };
    }

    internal static int Find(
        IReadOnlyList<GraphRoleDescriptor> roles,
        GraphRoleKind kind
    )
    {
        for (var index = 0; index < roles.Count; index++)
        {
            if (roles[index].Kind == kind)
            {
                return index;
            }
        }

        return -1;
    }

    internal sealed record PreparedRecurrence(
        PreparedGraphRecurrence? Periodic,
        PreparedCalendarRecurrence? Calendar,
        GraphWindowSet Exceptions
    );
}
