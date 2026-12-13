namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Continues bounded set scans through their unique, unchanged physical key order.</summary>
/// <remarks>Other coordinate domains retain their qualified native-address or offset reference path.</remarks>
internal sealed class GraphRelationalSetScanPosition : IDisposable
{
    private static readonly ConditionalWeakTable<GraphSourceDescriptor, Qualification> s_qualifications = new();
    private static readonly ConditionalWeakTable<GraphSourceDescriptor, Qualification> s_textQualifications = new();
    private readonly Expression[] _coordinates;
    private readonly GraphExecutionScope _execution;
    private readonly bool _joined;

    private readonly ParameterExpression _row;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private object?[]? _after;
    private bool _laterFrontier;

    private GraphRelationalSetScanPosition(
        GraphExecutionScope execution,
        ParameterExpression row,
        Expression[] coordinates,
        bool joined,
        LambdaExpression projection
    )
    {
        _execution = execution;
        _row = row;
        _coordinates = coordinates;
        _joined = joined;
        Projection = projection;
    }

    /// <summary>Gets the original payload followed by its complete internal continuation coordinates.</summary>
    internal LambdaExpression Projection { get; }

    /// <summary>Releases the single detached position, including failed and canceled source scans.</summary>
    public void Dispose()
    {
        if (_after is not { } position)
        {
            return;
        }

        _after = null;
        Array.Clear(position);
        _execution.Release(1);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Qualifies exact coordinate round trips without requiring optional graph-owned storage facts.</summary>
    internal static GraphRelationalSetScanPosition? TryCreate(
        GraphSourceDescriptor source,
        LambdaExpression projection,
        IEntityType currentMetadata,
        GraphExecutionScope execution,
        bool supportsTextSeeks = false
    )
    {
        var qualification = supportsTextSeeks
            ? s_textQualifications.GetValue(source, static key => new Qualification(Qualify(key, true)))
            : s_qualifications.GetValue(source, static key => new Qualification(Qualify(key, false)));

        if (qualification.Locator is not { } locator
            || projection.Body is not NewArrayExpression payload
            || projection.Parameters.Count != 1)
        {
            return null;
        }

        var row = projection.Parameters[0];
        var joined = row.Type != source.Metadata.ClrType;

        if (joined
            && (!row.Type.IsGenericType
                || row.Type.GetGenericTypeDefinition() != typeof(GraphRelationalSetJoin<>)
                || row
                    .Type
                    .GetGenericArguments()[0]
                != source.Metadata.ClrType))
        {
            return null;
        }

        var original = joined
            ? Expression.Property(row, "Original")
            : (Expression)row;

        var coordinates = new Expression[locator.Count
            + (joined
                ? 1
                : 0)];

        var offset = 0;

        if (joined)
        {
            var sequence = currentMetadata.FindProperty("Sequence");

            if (sequence is null
                || sequence.ClrType != typeof(long)
                || sequence.IsNullable
                || sequence.GetRelationalTypeMapping()
                    .Converter is not null)
            {
                return null;
            }

            coordinates[0] = GraphRelationalProjection.Property(Expression.Property(row, "Current"), sequence);
            offset = 1;
        }

        for (var index = 0; index < locator.Count; index++)
        {
            coordinates[index + offset] = GraphRelationalProjection.Property(original, locator[index]);
        }

        var values = new Expression[payload.Expressions.Count + coordinates.Length];

        for (var index = 0; index < payload.Expressions.Count; index++)
        {
            values[index] = payload.Expressions[index];
        }

        for (var index = 0; index < coordinates.Length; index++)
        {
            values[payload.Expressions.Count + index] = Expression.Convert(coordinates[index], typeof(object));
        }

        var extended = Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row);

        return new GraphRelationalSetScanPosition(execution, row, coordinates, joined, extended);
    }

    /// <summary>Restricts the existing scoped query without reopening a physical or temporary relation.</summary>
    internal IQueryable After(
        IQueryable original
    )
    {
        if (_after is null)
        {
            return original;
        }

        Expression greater = Expression.Constant(false);
        Expression prefix = Expression.Constant(true);

        for (var index = _joined
                ? 1
                : 0;
            index < _coordinates.Length;
            index++)
        {
            var column = _coordinates[index];
            var value = GraphRelationalProjection.Parameter(_after[index], column.Type);

            // WHY: EF translates the comparison against zero to native column ordering, including its collation.
            var comparison = column.Type == typeof(string)
                ? Expression.GreaterThan(
                    Expression.Call(typeof(string), nameof(string.Compare), null, column, value),
                    Expression.Constant(0))
                : Expression.GreaterThan(column, value);

            greater = Expression.OrElse(greater, Expression.AndAlso(prefix, comparison));

            prefix = Expression.AndAlso(prefix, GraphRelationalProjection.Equal(column, value));
        }

        if (_joined)
        {
            var sequence = _coordinates[0];
            var value = GraphRelationalProjection.Parameter(_after[0], sequence.Type);
            greater = _laterFrontier
                ? Expression.GreaterThan(sequence, value)
                : Expression.AndAlso(GraphRelationalProjection.Equal(sequence, value), greater);
        }

        // WHY: Exhaust the current frontier with an equality-bound sequence before discovering
        // later frontiers. A cross-frontier OR makes native planners sort/rescan every original prefix.
        return GraphRelationalSourceQuery.Where(original, Expression.Lambda(greater, _row));
    }

    /// <summary>Moves beyond an exhausted frontier without retaining or buffering another source row.</summary>
    internal bool TryNextFrontier()
    {
        if (!_joined
            || _after is null
            || _laterFrontier)
        {
            return false;
        }

        _laterFrontier = true;

        return true;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Retains one bounded position only after its entire source batch was successfully consumed.</summary>
    internal void MoveAfter(
        ReadOnlySpan<object?> position
    )
    {
        if (position.Length != _coordinates.Length)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A set scan omitted a complete physical continuation coordinate.");
        }

        if (_after is null)
        {
            _execution.Retain(1);

            try
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                _after = position.ToArray();
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }
        else
        {
            position.CopyTo(_after);
        }

        _laterFrontier = false;
    }

    private static IProperty[]? Qualify(
        GraphSourceDescriptor source,
        bool supportsTextSeeks
    )
    {
        var metadata = source.Metadata;
        _ = metadata.Model.GetRelationalModel();

        if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
            || metadata.BaseType is not null
            || metadata
                .GetDerivedTypes()
                .Any()
            || metadata.GetSqlQuery() is not null
            || metadata.GetFunctionName() is not null
            || metadata.GetViewName() is not null
            || metadata.FindPrimaryKey() is not { } key
            || metadata
                .GetTableMappings()
                .Take(2)
                .Count()
            != 1)
        {
            return null;
        }

        // WHY: Reject the first indexed physical key property lacking the required lossless native seek domain.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < key.Properties.Count; index++)
        {
            var property = key.Properties[index];
            var mapping = property.GetRelationalTypeMapping();

            if (supportsTextSeeks
                && !property.IsNullable
                && property.ClrType == typeof(string)
                && mapping.ClrType == typeof(string)
                && mapping.Converter is null
                && mapping.StoreTypeNameBase.Equals("TEXT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (property.IsNullable
                || property.ClrType != mapping.ClrType
                || mapping.Converter is not null
                || property.ClrType.IsEnum
                || Type.GetTypeCode(property.ClrType) is not
                    (TypeCode.SByte
                    or TypeCode.Byte
                    or TypeCode.Int16
                    or TypeCode.UInt16
                    or TypeCode.Int32
                    or TypeCode.UInt32
                    or TypeCode.Int64
                    or TypeCode.UInt64)
                || mapping.StoreTypeNameBase.ToLowerInvariant() is not
                    ("tinyint"
                    or "smallint"
                    or "mediumint"
                    or "int"
                    or "integer"
                    or "bigint"
                    or "int2"
                    or "int4"
                    or "int8"))
            {
                // WHY: Text/binary/GUID ordering and arbitrary codecs need their existing native
                // address proof; a numeric CLR type alone cannot establish a storage round trip.
                return null;
            }
        }

        // WHY: The source root already fixes every mapped graph-scope value. Repeating those
        // coordinates in a lexicographic OR hides the remaining PK range from native planners.
        var varying = key
            .Properties
            .Where(property => source.GraphKey?.Properties.Any(scope =>
                ReferenceEquals(scope.Metadata, property)) is not true)
            .ToArray();

        return varying.Length == 0
            ? null
            : varying;
    }

    private sealed record Qualification(IReadOnlyList<IProperty>? Locator);
}
