namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        private LambdaExpression? Lambda(
            JsonElement value
        ) => IsNull(value)
            ? null
            : Expr(value) as LambdaExpression ?? throw Invalid("A role binding is not a lambda.");

        private Expression Expr(
            JsonElement value
        )
        {
            var kind = Text(value[0]);

            switch (kind)
            {
                case "lambda":
                    return LambdaExpression(value);
                case "parameter":
                    return _parameters[value[1]
                        .GetInt32()];
                case "constant":
                    var constant = Constant(value[1]) ?? throw Invalid("An expression constant is missing.");
                    var underlying = Nullable.GetUnderlyingType(constant.ValueType);

                    return underlying is not null && constant.Value is not null
                        ? Expression.Convert(Expression.Constant(constant.Value, underlying), constant.ValueType)
                        : Expression.Constant(constant.Value, constant.ValueType);
                case "member":
                    return Expression.MakeMemberAccess(
                        IsNull(value[4])
                            ? null
                            : Expr(value[4]),
                        Member(
                            Resolve(value[1]),
                            Text(value[2]),
                            value[3]
                                .GetBoolean()));
                case "new":
                    return NewExpression(value);
                case "init":

                    return Expression.MemberInit(
                        (NewExpression)Expr(value[1]),
                        value[2]
                            .EnumerateArray()
                            .Select(binding => Expression.Bind(
                                Member(
                                    Resolve(binding[0]),
                                    Text(binding[1]),
                                    binding[2]
                                        .GetBoolean()),
                                Expr(binding[3]))));
                case "call":

                    return Expression.Call(
                        IsNull(value[2])
                            ? null
                            : Expr(value[2]),
                        Method(value[1])!,
                        value[3]
                            .EnumerateArray()
                            .Select(Expr));
                case "unary":
                    return Expression.MakeUnary(
                        EnumValue<ExpressionType>(value[2]),
                        Expr(value[3]),
                        Resolve(value[1]),
                        Method(value[4]));
                case "binary":
                    return Expression.MakeBinary(
                        EnumValue<ExpressionType>(value[1]),
                        Expr(value[2]),
                        Expr(value[3]),
                        value[4]
                            .GetBoolean(),
                        Method(value[5]),
                        Lambda(value[6]));
                case "conditional":
                    return Expression.Condition(Expr(value[1]), Expr(value[2]), Expr(value[3]));
                case "default":
                    return Expression.Default(Resolve(value[1]));
                case "array":
                    var element = Resolve(value[2]);
                    var expressions = value[3]
                        .EnumerateArray()
                        .Select(Expr);

                    // WHY: Each closed serialized tag admits only its own forms from the wider framework enum.
                    // ReSharper disable once SwitchExpressionHandlesSomeKnownEnumValuesWithExceptionInDefault
                    return EnumValue<ExpressionType>(value[1]) switch
                    {
                        ExpressionType.NewArrayInit => Expression.NewArrayInit(element, expressions),
                        ExpressionType.NewArrayBounds => Expression.NewArrayBounds(element, expressions),

                        // WHY: This serialized array tag admits only these two forms from the wider framework enum.
                        _ => throw Invalid("A declared array has an unknown construction form."),
                    };
                case "invoke":
                    return Expression.Invoke(
                        Expr(value[1]),
                        value[2]
                            .EnumerateArray()
                            .Select(Expr));
                case "type-test":

                    // WHY: Each closed serialized tag admits only its own forms from the wider framework enum.
                    // ReSharper disable once SwitchExpressionHandlesSomeKnownEnumValuesWithExceptionInDefault
                    return EnumValue<ExpressionType>(value[1]) switch
                    {
                        ExpressionType.TypeIs => Expression.TypeIs(Expr(value[2]), Resolve(value[3])),
                        ExpressionType.TypeEqual => Expression.TypeEqual(Expr(value[2]), Resolve(value[3])),

                        // WHY: Other ExpressionType values are not type tests; reject them before reading operands.
                        _ => throw Invalid("A declared type test has an unknown form."),
                    };
                default:
                    throw Invalid("An expression uses an unknown closed-profile node.");
            }
        }

        /// <summary>Reuses the declared parameter identities before reading a lambda body.</summary>
        private LambdaExpression LambdaExpression(
            JsonElement value
        )
        {
            var parameters = value[1]
                .EnumerateArray()
                .Select(parameter =>
                {
                    var id = parameter[0]
                        .GetInt32();

                    var type = Resolve(parameter[1]);

                    if (_parameters.TryGetValue(id, out var existing))
                    {
                        if (existing.Type != type)
                        {
                            throw Invalid("An expression parameter changes its declared type.");
                        }

                        return existing;
                    }

                    var created = Expression.Parameter(type, NullableText(parameter[2]));
                    _parameters.Add(id, created);

                    return created;
                })
                .ToArray();

            return Expression.Lambda(Expr(value[2]), parameters);
        }

        /// <summary>Resolves only the declared constructor and member association of a new expression.</summary>
        private NewExpression NewExpression(
            JsonElement value
        )
        {
            var constructedType = Resolve(value[1]);
            var arguments = value[3]
                .EnumerateArray()
                .Select(Expr)
                .ToArray();

            if (IsNull(value[2]))
            {
                return Expression.New(constructedType);
            }

            var constructor = constructedType.GetConstructor(
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic,
                    null,
                    value[2]
                        .EnumerateArray()
                        .Select(Resolve)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(),
                    null)
                ?? throw Invalid("A declared expression constructor is missing.");

            return IsNull(value[4])
                ? Expression.New(constructor, arguments)
                : Expression.New(
                    constructor,
                    arguments,
                    value[4]
                        .EnumerateArray()
                        .Select(name =>
                            (MemberInfo?)constructedType.GetProperty(
                                Text(name),
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            ?? constructedType.GetField(
                                Text(name),
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            ?? throw Invalid("A declared constructed member is missing.")));
        }

        private MethodInfo? Method(
            JsonElement value
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 5);
            var type = Resolve(value[0]);
            var name = Text(value[1]);
            var isStatic = value[2]
                .GetBoolean();

            var generic = value[3]
                .EnumerateArray()
                .Select(Resolve)
                .ToArray();

            var parameters = value[4]
                .EnumerateArray()
                .Select(Resolve)
                .ToArray();

            foreach (var candidate in type.GetMethods(
                BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.Static
                | BindingFlags.Instance))
            {
                if (candidate.Name != name
                    || candidate.IsStatic != isStatic
                    || candidate.GetGenericArguments()
                        .Length
                    != generic.Length)
                {
                    continue;
                }

                var method = generic.Length == 0
                    ? candidate
                    : candidate.MakeGenericMethod(generic);

                if (method
                    .GetParameters()
                    .Select(parameter => parameter.ParameterType)
                    .SequenceEqual(parameters))
                {
                    return method;
                }
            }

            throw Invalid("A declared expression method is missing from its known type.");
        }

        private static MemberInfo Member(
            Type type,
            string name,
            bool field
        ) => field
            ? type.GetField(
                name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw Invalid("A declared expression field is missing.")
            : type.GetProperty(
                name,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw Invalid("A declared expression property is missing.");
    }
}
