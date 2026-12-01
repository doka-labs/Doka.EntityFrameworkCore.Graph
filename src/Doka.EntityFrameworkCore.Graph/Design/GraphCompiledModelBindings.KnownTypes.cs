namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    /// <summary>Types a profile may name, registered with their generic arguments but not their members.</summary>
    private static readonly Type[] s_coreKnownTypes =
    [
        typeof(object),
        typeof(string),
        typeof(bool),
        typeof(char),
        typeof(byte),
        typeof(sbyte),
        typeof(short),
        typeof(ushort),
        typeof(int),
        typeof(uint),
        typeof(long),
        typeof(ulong),
        typeof(decimal),
        typeof(double),
        typeof(float),
        typeof(Guid),
        typeof(DateTime),
        typeof(DateTimeOffset),
        typeof(TimeSpan),
        typeof(DateTimeKind),
        typeof(DayOfWeek),
        typeof(Type),
        typeof(EF),
        typeof(Enumerable),
        typeof(Queryable),
        typeof(Math),
        typeof(MathF),
        typeof(Convert),
        typeof(Nullable<>),
        typeof(List<>),
        typeof(IEnumerable<>),
        typeof(ICollection<>),
        typeof(IReadOnlyList<>),
        typeof(IReadOnlyCollection<>),
        typeof(IQueryable<>),
        typeof(IOrderedQueryable<>),
        typeof(IOrderedEnumerable<>),
        typeof(Expression<>),
        typeof(Func<>),
        typeof(Func<,>),
        typeof(Func<,,>),
        typeof(Func<,,,>),
        typeof(Func<,,,,>),
        typeof(Func<,,,,,>),
        typeof(GraphValue<>),
        typeof(GraphKeyShape<,>),
        typeof(SimpleEdgeKey<>),
        typeof(ValueTuple<>),
        typeof(ValueTuple<,>),
        typeof(ValueTuple<,,>),
        typeof(ValueTuple<,,,>),
        typeof(ValueTuple<,,,,>),
        typeof(ValueTuple<,,,,,>),
        typeof(ValueTuple<,,,,,,>),
        typeof(ValueTuple<,,,,,,,>),
        typeof(StringComparer),
        typeof(StringComparison),
    ];

    /// <summary>Core value types whose public members a profile may also name.</summary>
    private static readonly Type[] s_expandedKnownTypes =
    [
        typeof(GraphRecurrence),
        typeof(GraphRecurrenceBounds),
        typeof(GraphCalendarPattern),
        typeof(GraphCalendarWindow),
        typeof(GraphClockResolution),
        typeof(GraphTimeWindow),
        typeof(GraphDurationSectionKind),
        typeof(GraphEdgeAvailabilityRule),
        typeof(GraphKind),
        typeof(EdgeKind),
        typeof(GraphTimePrecision),
        typeof(GraphTimePrecisionLoss),
    ];

    /// <summary>Collects every type token a profile may name and drops tokens shared by different types.</summary>
    private readonly struct KnownTypeInventory
    {
        private readonly Type _accessType;
        private readonly HashSet<string> _ambiguous = new(StringComparer.Ordinal);
        private readonly HashSet<Assembly> _hostAssemblies;
        private readonly HashSet<Type> _visited = [];

        internal KnownTypeInventory(
            IModel model,
            Type accessType
        )
        {
            _accessType = accessType;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _hostAssemblies = model
                .GetEntityTypes()
                .Where(entity => entity.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                    ?.Value is not true)
                .Where(entity => entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is null)
                .Select(entity => entity.ClrType.Assembly)
                .Append(accessType.Assembly)
                .ToHashSet();
        }

        internal Dictionary<string, Type> Known { get; } = new(StringComparer.Ordinal);

        internal void Add(
            Type type,
            bool expandCore = false
        )
        {
            while (true)
            {
                if (type.IsGenericParameter
                    || type.IsByRef
                    || type.IsPointer
                    || !_visited.Add(type))
                {
                    return;
                }

                Register(type);

                if (type.IsArray)
                {
                    type = type.GetElementType()!;
                    expandCore = false;
                    continue;
                }

                if (type.IsGenericType)
                {
                    var generic = type.GetGenericTypeDefinition();
                    Register(generic);

                    foreach (var argument in type.GetGenericArguments())
                    {
                        Add(argument);
                    }
                }

                if (type.IsGenericTypeDefinition
                    || type.IsPrimitive
                    || type.IsEnum
                    || type == typeof(string)
                    || type == typeof(object)
                    || (!expandCore && !_hostAssemblies.Contains(type.Assembly)))
                {
                    return;
                }

                if (type.BaseType is { } parent)
                {
                    Add(parent);
                }

                foreach (var property in type.GetProperties(
                    BindingFlags.Public
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly))
                {
                    Add(
                        property.PropertyType,
                        expandCore && property.PropertyType.Assembly == typeof(GraphRecurrence).Assembly);
                }

                foreach (var field in type.GetFields(
                    BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly))
                {
                    Add(field.FieldType, expandCore && field.FieldType.Assembly == typeof(GraphRecurrence).Assembly);
                }

                if (expandCore || type == _accessType)
                {
                    foreach (var nested in type.GetNestedTypes(BindingFlags.Public))
                    {
                        Add(nested, expandCore);
                    }
                }

                break;
            }
        }

        private void Register(
            Type type
        )
        {
            var token = TypeToken(type);

            if (_ambiguous.Contains(token))
            {
                return;
            }

            if (Known.TryGetValue(token, out var existing)
                && existing != type)
            {
                Known.Remove(token);
                _ambiguous.Add(token);
            }
            else
            {
                Known[token] = type;
            }
        }
    }
}
