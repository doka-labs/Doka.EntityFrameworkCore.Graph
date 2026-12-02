namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphKeyExpressionShape
{
    private static void CollectPartPaths(
        Expression expression,
        string prefix,
        ICollection<string> paths
    )
    {
        switch (expression)
        {
            case NewExpression { Members: { } members } constructed:
                for (var index = 0; index < members.Count; index++)
                {
                    var path = prefix.Length == 0
                        ? members[index].Name
                        : prefix + "." + members[index].Name;

                    CollectPartPaths(constructed.Arguments[index], path, paths);
                }

                break;
            case NewExpression constructed:
                CollectConstructorPaths(constructed, prefix, paths);
                break;
            case MemberInitExpression initialized:
                if (initialized.NewExpression.Arguments.Count != 0)
                {
                    CollectConstructorPaths(initialized.NewExpression, prefix, paths);
                }

                // WHY: Keep ordered index access to collect expression bindings in their existing member order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < initialized.Bindings.Count; index++)
                {
                    var binding = initialized.Bindings[index];

                    if (binding is not MemberAssignment assignment)
                    {
                        throw new ArgumentException("Component shapes require explicit member assignments.");
                    }

                    var path = prefix.Length == 0
                        ? binding.Member.Name
                        : prefix + "." + binding.Member.Name;

                    CollectPartPaths(assignment.Expression, path, paths);
                }

                break;
            case MemberExpression:
            case ParameterExpression:
                paths.Add(prefix);
                break;
            default:
                throw new ArgumentException("The component shape must name each projected member explicitly.");
        }
    }

    private static void CollectConstructorPaths(
        NewExpression constructed,
        string prefix,
        ICollection<string> paths
    )
    {
        var constructor = constructed.Constructor
            ?? throw new ArgumentException("Component construction requires explicit constructor metadata.");

        var parameters = constructor.GetParameters();
        var members = constructed.Type.GetMembers(
            BindingFlags.Public | BindingFlags.Instance);

        var tuple = IsValueTuple(constructed.Type);

        for (var index = 0; index < parameters.Length; index++)
        {
            var memberName = ConstructorMemberName(members, parameters[index], index, tuple);
            var path = prefix.Length == 0
                ? memberName
                : prefix + "." + memberName;

            CollectPartPaths(constructed.Arguments[index], path, paths);
        }
    }

    private static string ConstructorMemberName(
        MemberInfo[] members,
        ParameterInfo parameter,
        int index,
        bool tuple
    )
    {
        var expectedName = tuple switch
        {
            true => index switch
            {
                7 => "Rest",
                _ => "Item" + (index + 1).ToString(CultureInfo.InvariantCulture),
            },
            _ => parameter.Name,
        };

        string? result = null;

        // WHY: Ordinary constructors use camelCase parameters for PascalCase members. Require a unique
        // ordinal case-insensitive, type-compatible member without running getters or inferring constructor
        // assignments; genuine tuple positions keep their fixed runtime member names.
        var comparer = tuple
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;

        foreach (var member in members)
        {
            if (!comparer.Equals(member.Name, expectedName))
            {
                continue;
            }

            var type = member switch
            {
                PropertyInfo { GetMethod.IsStatic: false } property when property.GetIndexParameters()
                        .Length
                    == 0 => property.PropertyType,
                FieldInfo { IsStatic: false } field => field.FieldType,
                _ => null,
            };

            if (type != parameter.ParameterType)
            {
                continue;
            }

            if (result is not null)
            {
                throw new ArgumentException(
                    "A component constructor parameter has ambiguous readable member metadata.");
            }

            result = member.Name;
        }

        return result
            ?? throw new ArgumentException(
                "Each component constructor parameter must name one readable member of its type.");
    }

    private static bool IsValueTuple(
        Type type
    )
    {
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();

        return definition == typeof(ValueTuple<>)
            || definition == typeof(ValueTuple<,>)
            || definition == typeof(ValueTuple<,,>)
            || definition == typeof(ValueTuple<,,,>)
            || definition == typeof(ValueTuple<,,,,>)
            || definition == typeof(ValueTuple<,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,,>);
    }

    private static string MemberPath(
        Expression expression,
        ParameterExpression parameter
    )
    {
        List<string> members = [];

        while (expression is MemberExpression member)
        {
            members.Add(member.Member.Name);
            expression = member.Expression ?? throw new ArgumentException("Static members are not key components.");
        }

        if (expression != parameter)
        {
            throw new ArgumentException("Each key component must be rooted in its declared input parameter.");
        }

        members.Reverse();

        return string.Join(".", members);
    }
}
