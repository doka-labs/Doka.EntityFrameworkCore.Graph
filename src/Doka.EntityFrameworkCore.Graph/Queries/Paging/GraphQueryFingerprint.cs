namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Produces a process-independent semantic binding without serializing arbitrary CLR objects.</summary>
internal static class GraphQueryFingerprint
{
    internal static string Create(
        string rootBinding,
        IReadOnlyList<LambdaExpression> stages,
        IReadOnlyList<GraphQueryOrder> order
    )
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue("doka-query-binding-1");
            writer.WriteStringValue(rootBinding);
            var visitor = new FingerprintVisitor(writer);

            // WHY: Visit the indexed stage description in its declared fingerprint order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < stages.Count; index++)
            {
                visitor.Visit(stages[index]);
            }

            writer.WriteStartArray();

            // WHY: Emit each indexed order term before its converter expressions in the same binding.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < order.Count; index++)
            {
                var term = order[index];
                writer.WriteStartArray();
                writer.WriteBooleanValue(term.Descending);
                writer.WriteBooleanValue(term.AscendingNullsFirst);
                visitor.Visit(term.Key);

                if (term.PositionConverter is { } converter)
                {
                    visitor.Visit(converter.ConvertToProviderExpression);
                    visitor.Visit(converter.ConvertFromProviderExpression);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        }

        return Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan));
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal static string CreateKeyBinding(
        IReadOnlyList<object?> qualifiedComponents
    )
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue("doka-qualified-key-1");

            // WHY: Qualified key components enter the binding in their indexed coordinate order.
            for (var index = 0; index < qualifiedComponents.Count; index++)
            {
                GraphScalarValueCodec.Write(writer, qualifiedComponents[index]);
            }

            writer.WriteEndArray();
        }

        return Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan));
    }

    private sealed class FingerprintVisitor : ExpressionVisitor
    {
        private readonly Dictionary<ParameterExpression, int> _parameters = new();
        private readonly Utf8JsonWriter _writer;

        internal FingerprintVisitor(
            Utf8JsonWriter writer
        )
        {
            _writer = writer;
        }

        public override Expression? Visit(
            Expression? node
        )
        {
            if (node is null)
            {
                _writer.WriteNullValue();
                return null;
            }

            _writer.WriteStartArray();
            _writer.WriteStringValue(node.NodeType.ToString());
            _writer.WriteStringValue(node.Type.FullName);
            var result = base.Visit(node);
            _writer.WriteEndArray();

            return result;
        }

        protected override Expression VisitConstant(
            ConstantExpression node
        )
        {
            WriteBindingValue(node.Value);
            return node;
        }

        protected override Expression VisitParameter(
            ParameterExpression node
        )
        {
            if (!_parameters.TryGetValue(node, out var ordinal))
            {
                ordinal = _parameters.Count;
                _parameters.Add(node, ordinal);
            }

            _writer.WriteNumberValue(ordinal);

            return node;
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            _writer.WriteStringValue(node.Member.DeclaringType?.FullName);
            _writer.WriteStringValue(node.Member.Name);

            if (TryReadCaptured(node, out var value))
            {
                WriteBindingValue(value);
                return node;
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            _writer.WriteStringValue(node.Method.DeclaringType?.FullName);
            _writer.WriteStringValue(node.Method.Name);

            foreach (var argument in node.Method.GetGenericArguments())
            {
                _writer.WriteStringValue(argument.FullName);
            }

            return base.VisitMethodCall(node);
        }

        protected override MemberBinding VisitMemberBinding(
            MemberBinding node
        )
        {
            _writer.WriteStartArray();
            _writer.WriteStringValue(node.BindingType.ToString());
            _writer.WriteStringValue(node.Member.DeclaringType?.FullName);
            _writer.WriteStringValue(node.Member.MemberType.ToString());
            _writer.WriteStringValue(node.Member.Name);
            var result = base.VisitMemberBinding(node);
            _writer.WriteEndArray();

            return result;
        }

        protected override ElementInit VisitElementInit(
            ElementInit node
        )
        {
            _writer.WriteStartArray();
            _writer.WriteStringValue(node.AddMethod.DeclaringType?.FullName);
            _writer.WriteStringValue(node.AddMethod.Name);

            foreach (var parameter in node.AddMethod.GetParameters())
            {
                _writer.WriteStringValue(parameter.ParameterType.FullName);
            }

            var result = base.VisitElementInit(node);
            _writer.WriteEndArray();

            return result;
        }

        protected override Expression VisitNew(
            NewExpression node
        )
        {
            if (node.Members is { } members)
            {
                // WHY: Constructor member positions are part of the expression's fingerprint.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < members.Count; index++)
                {
                    _writer.WriteStringValue(members[index].Name);
                }
            }

            return base.VisitNew(node);
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            _writer.WriteStringValue(
                node.GetType()
                    .FullName);

            var entityType = node
                .GetType()
                .GetProperty("EntityType")
                ?.GetValue(node) as IReadOnlyEntityType;

            _writer.WriteStringValue(entityType?.Name);

            return base.VisitExtension(node);
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private static bool TryReadCaptured(
            Expression expression,
            out object? value
        )
        {
            switch (expression)
            {
                case ConstantExpression constant:
                    value = constant.Value;
                    return true;
                case MemberExpression { Member: FieldInfo { IsStatic: true } staticField, Expression: null }:
                    _ = GraphScalarValueCodec.TypeTag(staticField.FieldType);
                    value = staticField.GetValue(null);

                    return true;
                case MemberExpression { Member: FieldInfo field, Expression: { } owner }
                    when TryReadCaptured(owner, out var target):
                    value = field.GetValue(target);
                    return true;
                default:
                    value = null;
                    return false;
            }
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private void WriteBindingValue(
            object? value
        )
        {
            if (value is null)
            {
                GraphScalarValueCodec.Write(_writer, null);
                return;
            }

            if (value is Type type)
            {
                _writer.WriteStringValue(type.FullName);
                return;
            }

            if (value.GetType()
                .IsEnum)
            {
                _writer.WriteStringValue(
                    value.GetType()
                        .FullName);

                _writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));

                return;
            }

            if (value is IQueryable)
            {
                throw new FormatException("A captured query requires an explicit qualified query composition.");
            }

            if (value is IEnumerable sequence and not (string or byte[]))
            {
                var sequenceType = value.GetType();
                var definition = sequenceType.IsGenericType
                    ? sequenceType.GetGenericTypeDefinition()
                    : null;

                if ((sequenceType.IsArray && sequenceType.GetArrayRank() == 1)
                    || definition == typeof(List<>)
                    || definition == typeof(HashSet<>))
                {
                    _writer.WriteStartArray();

                    if (definition == typeof(HashSet<>))
                    {
                        // WHY: A set's insertion and bucket order is not part of its query value semantics.
                        List<string> components = [];

                        foreach (var component in sequence)
                        {
                            var buffer = new ArrayBufferWriter<byte>();

                            using (var scalar = new Utf8JsonWriter(buffer))
                            {
                                GraphScalarValueCodec.Write(scalar, component);
                            }

                            components.Add(Encoding.UTF8.GetString(buffer.WrittenSpan));
                        }

                        components.Sort(StringComparer.Ordinal);

                        // WHY: The private component list is emitted in its established ordinal sort order.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        for (var index = 0; index < components.Count; index++)
                        {
                            _writer.WriteRawValue(components[index], skipInputValidation: true);
                        }
                    }
                    else
                    {
                        foreach (var component in sequence)
                        {
                            GraphScalarValueCodec.Write(_writer, component);
                        }
                    }

                    _writer.WriteEndArray();

                    return;
                }

                throw new FormatException("A deferred or custom sequence is outside the closed query binding model.");
            }

            GraphScalarValueCodec.Write(_writer, value);
        }
    }
}
