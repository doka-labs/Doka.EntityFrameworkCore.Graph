namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphManifestCodeGenerator
{
    private sealed partial class ProfileWriter
    {
        private string Type(
            Type type
        )
        {
            var token = GraphCompiledModelBindings.TypeToken(type);

            if (!_shape
                && !GraphCompiledModelBindings.TryResolveType(token, _knownTypes, out _))
            {
                Fail("Type '" + type + "' is not a model, canonical-key, core, or declared handle type.");
            }

            return token;
        }

        private object?[]? Expr(
            Expression? expression
        )
        {
            if (expression is null)
            {
                return null;
            }

            if (_shape && _expressionDepth == 0)
            {
                _parameters.Clear();
            }

            _expressionDepth++;

            try
            {
                return EncodeCore(expression) ?? EncodeOpaque(expression);
            }
            finally
            {
                _expressionDepth--;
            }
        }

        private object?[]? EncodeCore(
            Expression expression
        ) => EncodeStructure(expression) ?? EncodeOperator(expression);

        private object?[]? EncodeStructure(
            Expression expression
        ) => expression switch
        {
            LambdaExpression lambda =>
            [
                "lambda", lambda
                    .Parameters
                    .Select(Parameter)
                    .ToArray(),
                Expr(lambda.Body),
            ],
            ParameterExpression parameter => ["parameter", ParameterId(parameter)],
            ConstantExpression constant =>
            [
                "constant",
                Constant(new GraphConstantValue(constant.Type, constant.Value)),
            ],
            MemberExpression member =>
            [
                "member", Type(member.Member.DeclaringType!), member.Member.Name,
                member.Member is FieldInfo, Expr(member.Expression),
            ],
            NewExpression constructed =>
            [
                "new", Type(constructed.Type),
                constructed
                    .Constructor
                    ?.GetParameters()
                    .Select(parameter => Type(parameter.ParameterType))
                    .ToArray(),
                constructed
                    .Arguments
                    .Select(Expr)
                    .ToArray(),
                constructed
                    .Members
                    ?.Select(member => member.Name)
                    .ToArray(),
            ],
            MemberInitExpression initialized =>
            [
                "init", Expr(initialized.NewExpression),
                initialized
                    .Bindings
                    .Select(Binding)
                    .ToArray(),
            ],
            MethodCallExpression call =>
            [
                "call", Method(call.Method), Expr(call.Object),
                call
                    .Arguments
                    .Select(Expr)
                    .ToArray(),
            ],
            _ => null,
        };

        private object?[]? EncodeOperator(
            Expression expression
        ) => expression switch
        {
            UnaryExpression unary =>
            [
                "unary", Type(unary.Type), (int)unary.NodeType,
                Expr(unary.Operand), Method(unary.Method),
            ],
            BinaryExpression binary =>
            [
                "binary", (int)binary.NodeType, Expr(binary.Left), Expr(binary.Right),
                binary.IsLiftedToNull, Method(binary.Method), Expr(binary.Conversion),
            ],
            ConditionalExpression conditional =>
            [
                "conditional", Expr(conditional.Test), Expr(conditional.IfTrue),
                Expr(conditional.IfFalse),
            ],
            DefaultExpression empty => ["default", Type(empty.Type)],
            NewArrayExpression array =>
            [
                "array", (int)array.NodeType, Type(array.Type.GetElementType()!),
                array
                    .Expressions
                    .Select(Expr)
                    .ToArray(),
            ],
            InvocationExpression invocation =>
            [
                "invoke", Expr(invocation.Expression),
                invocation
                    .Arguments
                    .Select(Expr)
                    .ToArray(),
            ],
            TypeBinaryExpression test =>
            [
                "type-test", (int)test.NodeType,
                Expr(test.Expression), Type(test.TypeOperand),
            ],
            _ => null,
        };

        private object?[] EncodeOpaque(
            Expression expression
        ) => expression switch
        {
            BlockExpression block when _shape =>
            [
                "opaque-expression", 1, (int)block.NodeType, Type(block.Type),
                block
                    .Variables
                    .Select(Parameter)
                    .ToArray(),
                block
                    .Expressions
                    .Select(Expr)
                    .ToArray(),
            ],
            IndexExpression index when _shape =>
            [
                "opaque-expression", 1, (int)index.NodeType, Type(index.Type),
                index.Indexer?.DeclaringType is { } owner
                    ? Type(owner)
                    : null,
                index.Indexer?.Name,
                Expr(index.Object), index
                    .Arguments
                    .Select(Expr)
                    .ToArray(),
            ],
            ListInitExpression list when _shape =>
            [
                "opaque-expression", 1, (int)list.NodeType, Type(list.Type),
                Expr(list.NewExpression), list
                    .Initializers
                    .Select(item => new object?[]
                    {
                        Method(item.AddMethod),
                        item
                            .Arguments
                            .Select(Expr)
                            .ToArray(),
                    })
                    .ToArray(),
            ],
            _ when _shape =>
            [
                "opaque-expression", 1, (int)expression.NodeType,
                Type(expression.Type), Type(expression.GetType()),
            ],
            _ => Unsupported(
                "Expression '"
                + expression.NodeType
                + "' is outside the closed compiled profile."),
        };

        private object?[] Parameter(
            ParameterExpression parameter
        ) => [ParameterId(parameter), Type(parameter.Type), parameter.Name];

        private int ParameterId(
            ParameterExpression parameter
        )
        {
            if (!_parameters.TryGetValue(parameter, out var id))
            {
                id = _parameters.Count;
                _parameters.Add(parameter, id);
            }

            return id;
        }

        private object?[] Binding(
            MemberBinding binding
        ) => binding is MemberAssignment assignment
            ?
            [
                Type(binding.Member.DeclaringType!), binding.Member.Name, binding.Member is FieldInfo,
                Expr(assignment.Expression),
            ]
            : Unsupported("Only explicit member assignments are in the closed compiled profile.");

        private object?[]? Method(
            MethodInfo? method
        ) => method is null
            ? null
            :
            [
                method.DeclaringType is { } declaring
                    ? Type(declaring)
                    : null,
                method.Name, method.IsStatic,
                method.IsGenericMethod
                    ? method
                        .GetGenericArguments()
                        .Select(Type)
                        .ToArray()
                    : Array.Empty<string>(),
                method
                    .GetParameters()
                    .Select(parameter => Type(parameter.ParameterType))
                    .ToArray(),
            ];
    }
}
