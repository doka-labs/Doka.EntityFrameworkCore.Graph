namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Compares a single UTC interval directly on its qualified original row.</summary>
internal sealed class GraphRelationalIntervalPredicate
{
    private readonly GraphRoleDescriptor _end;
    private readonly DateTime _instant;
    private readonly GraphRoleDescriptor? _presence;
    private readonly GraphRoleDescriptor _start;
    private readonly bool _ticks;

    private GraphRelationalIntervalPredicate(
        GraphRoleDescriptor start,
        GraphRoleDescriptor end,
        GraphRoleDescriptor? presence,
        DateTime instant,
        bool ticks
    )
    {
        _start = start;
        _end = end;
        _presence = presence;
        _instant = instant;
        _ticks = ticks;
    }

    /// <summary>Leaves recurrences, custom clock codecs and text storage to the reference path.</summary>
    internal static GraphRelationalIntervalPredicate? TryCreate(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        DateTime instant
    )
    {
        var start = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.ValidityStart);
        var end = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.ValidityEnd);
        var presence = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.ValidityPresence);

        if (start?.Properties.Count is not 1
            || end?.Properties.Count is not 1
            || (presence is not null
                && (presence.Properties.Count != 1
                    || presence
                        .Properties[0]
                        .Metadata
                        .GetRelationalTypeMapping()
                        .Converter is not null
                    || (presence.Flags & GraphRoleFlags.Multiple) != 0))
            || descriptor.Sources.Any(child => StringComparer.Ordinal.Equals(child.OwnerPath, source.Path)
                && child.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence))
        {
            return null;
        }

        var left = start
            .Properties[0]
            .Metadata
            .GetRelationalTypeMapping();

        var right = end
            .Properties[0]
            .Metadata
            .GetRelationalTypeMapping();

        if (left.Converter is DateTimeToTicksConverter
            && right.Converter is DateTimeToTicksConverter)
        {
            return new GraphRelationalIntervalPredicate(start, end, presence, instant, true);
        }

        if (left.Converter is not null
            || right.Converter is not null
            || !StringComparer.OrdinalIgnoreCase.Equals(left.StoreType, right.StoreType))
        {
            return null;
        }

        var type = left.StoreTypeNameBase.ToLowerInvariant();

        if (type is not ("datetime" or "datetime2" or "timestamp with time zone" or "timestamp without time zone")
            || (type is "datetime" && instant.Year < 1000))
        {
            return null;
        }

        // WHY: No stored boundary lies between a complete microsecond and the next tick within it.
        // Floor only the comparison parameter so a provider cannot round it across an exclusive end.
        if (descriptor.TimePolicy?.Precision is GraphTimePrecision.Microseconds)
        {
            instant = instant.AddTicks(-(instant.Ticks % TimeSpan.TicksPerMicrosecond));
        }

        if (type is "timestamp without time zone")
        {
            instant = DateTime.SpecifyKind(instant, DateTimeKind.Unspecified);
        }

        return new GraphRelationalIntervalPredicate(start, end, presence, instant, false);
    }

    /// <summary>Exposes only physical UTC boundaries after the same comparison normalization as EF.</summary>
    internal (GraphPropertyDescriptor Start, GraphPropertyDescriptor End, DateTime Instant)? PhysicalBounds()
    {
        if (_ticks
            || _presence is not null
            || !DirectBoundary(_start)
            || !DirectBoundary(_end))
        {
            return null;
        }

        return (_start.Properties[0], _end.Properties[0], _instant);
    }

    /// <summary>Recognizes a direct timestamp column, including the built-in nullable lift.</summary>
    internal static bool DirectBoundary(
        GraphRoleDescriptor role
    )
    {
        if (role.Properties is not [var property])
        {
            return false;
        }

        // WHY: SingleInterval lifts non-nullable DateTime columns to DateTime?.
        // Only the built-in lift preserves the comparison against the physical column.
        var body = role.Expression?.Body;
        if (body is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } lift
            && lift.Type == typeof(DateTime?)
            && lift.Operand.Type == typeof(DateTime))
        {
            body = lift.Operand;
        }

        return property.NativeFacts is [{ ColumnName: not null }]
            && (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
            && body is MemberExpression member
            && member.Expression == role.Expression!.Parameters[0]
            && member.Member == property.Metadata.PropertyInfo;
    }

    /// <summary>Preserves the validation of present intervals even outside the queried traversal.</summary>
    internal Task<bool> HasInvalidAsync(
        IQueryable root,
        CancellationToken cancellationToken
    )
    {
        var row = Expression.Parameter(root.ElementType, "original");
        var start = Bound(_start, row);
        var end = Bound(_end, row);
        var invalid = Present(row, Expression.GreaterThanOrEqual(start, end));

        if (_ticks)
        {
            // WHY: A malformed ticks column fails materialization even for an absent window.
            invalid = Expression.OrElse(invalid, Expression.OrElse(InvalidTicks(start), InvalidTicks(end)));
        }

        return GraphRelationalSourceQuery
            .Select<bool>(root, Expression.Lambda(invalid, row))
            .AnyAsync(value => value, cancellationToken);
    }

    /// <summary>Applies half-open bounds and the independent empty-window marker in SQL.</summary>
    internal Expression Admitted(
        Expression row
    )
    {
        var start = Bound(_start, row);
        var end = Bound(_end, row);
        var at = GraphRelationalProjection.Parameter(_instant, typeof(DateTime?));
        var absent = Expression.Constant(null, typeof(DateTime?));

        return Present(
            row,
            Expression.AndAlso(
                Expression.OrElse(Expression.Equal(start, absent), Expression.LessThanOrEqual(start, at)),
                Expression.OrElse(Expression.Equal(end, absent), Expression.GreaterThan(end, at))));
    }

    private Expression Present(
        Expression row,
        Expression condition
    ) => _presence is null
        ? condition
        : Expression.AndAlso(GraphRelationalFeatureProjection.Read(_presence, row), condition);

    private static UnaryExpression Bound(
        GraphRoleDescriptor role,
        Expression row
    ) => Expression.Convert(GraphRelationalFeatureProjection.Read(role, row), typeof(DateTime?));

    private static BinaryExpression InvalidTicks(
        Expression bound
    ) => Expression.OrElse(
        Expression.LessThan(bound, GraphRelationalProjection.Parameter(DateTime.MinValue, typeof(DateTime?))),
        Expression.GreaterThan(bound, GraphRelationalProjection.Parameter(DateTime.MaxValue, typeof(DateTime?))));
}
