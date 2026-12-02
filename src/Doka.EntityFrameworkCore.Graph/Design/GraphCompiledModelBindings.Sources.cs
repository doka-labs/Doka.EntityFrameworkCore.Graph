namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        private GraphSourceDescriptor Source(
            JsonElement value
        )
        {
            RequireArray(value, 14);
            var entity = _model.FindEntityType(Text(value[1])) ?? throw Invalid("A generated graph source is missing.");
            var creation = value[13]
                .EnumerateArray()
                .Select(Creation)
                .ToArray();

            var properties = entity
                .GetProperties()
                .ToHashSet();

            if (creation.Length != properties.Count
                || !properties.SetEquals(creation.Select(item => item.Property.Metadata)))
            {
                throw Invalid("Native creation requires every destination exactly once.");
            }

            return new GraphSourceDescriptor(
                Text(value[0]),
                entity,
                EnumValue<GraphSourceKind>(value[2]),
                value[3]
                    .GetBoolean(),
                NullableText(value[4]),
                Key(value[5]),
                Key(value[6]),
                Key(value[7]),
                Key(value[8]),
                OptionalProperty(value[9]),
                value[10]
                    .EnumerateArray()
                    .Select(order =>
                        new GraphOrderDescriptor(
                            Property(order[0]),
                            order[1]
                                .GetBoolean()))
                    .ToArray(),
                value[11]
                    .EnumerateArray()
                    .Select(Role)
                    .ToArray(),
                Proof(value[12]),
                creation);
        }

        /// <summary>Rejects incomplete creation tuples before native insertion can consume their permissions.</summary>
        private GraphCreationPropertyDescriptor Creation(
            JsonElement value
        )
        {
            RequireArray(value, 3);
            var property = Property(value[0], false);
            RequireArray(value[2], 5);
            var facts = new GraphNativeCreationFacts(
                value[2][0]
                    .GetBoolean(),
                value[2][1]
                    .GetBoolean(),
                value[2][2]
                    .GetBoolean(),
                value[2][3]
                    .GetBoolean(),
                EnumValue<PropertySaveBehavior>(value[2][4]));

            return new GraphCreationPropertyDescriptor(property, EnumValue<GraphCreationValueSource>(value[1]), facts);
        }

        private GraphRoleDescriptor Role(
            JsonElement value
        )
        {
            RequireArray(value, 10);
            var flags = value[7]
                .GetInt32();

            if ((flags & ~127) != 0)
            {
                throw Invalid("The graph role contains unknown form flags.");
            }

            return new GraphRoleDescriptor(
                EnumValue<GraphRoleKind>(value[0]),
                value[1]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                NullableText(value[2]),
                Lambda(value[3]),
                NullableText(value[4]),
                IsNull(value[5])
                    ? null
                    : Resolve(value[5]),
                Constant(value[6]),
                (GraphRoleFlags)flags,
                NullableText(value[8]),
                Key(value[9]));
        }

        private GraphKeyDescriptor? Key(
            JsonElement value,
            bool fixedDomain = false
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 3);

            if (value[0]
                    .GetInt32()
                != GraphManifest.CanonicalKeyFormat)
            {
                throw Invalid("The canonical component tuple version is unknown.");
            }

            var components = value[2]
                .EnumerateArray()
                .Select(component => Component(component, fixedDomain))
                .ToArray();

            value = value[1];

            RequireArray(value, 13);
            var read = Lambda(value[2]);

            if (fixedDomain)
            {
                if (_fixedInstance is not { } fixedKey
                    || read?.Body is not ConstantExpression constant
                    || constant.Type != fixedKey.ValueType
                    || !FixedInstanceComparer()
                        .Equals(constant.Value, fixedKey.Value))
                {
                    throw Invalid(
                        "A serialized fixed domain projection differs from its existing mapped instance key.");
                }

                // WHY: Equal decoded structural values are distinct objects. After actual EF key
                // comparison, borrow the existing fixed constant for both the read and component;
                // the ordinary key descriptor then validates one authority without a new CLR comparer.
                read = Expression.Lambda(Expression.Constant(fixedKey.Value, fixedKey.ValueType), read.Parameters);
            }

            return new GraphKeyDescriptor(
                Resolve(value[0]),
                value[1]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                read,
                Lambda(value[3]),
                Lambda(value[4]),
                NullableText(value[5]),
                NullableText(value[6]),
                EnumValue<GraphEndpointBindingKind>(value[7]),
                value[8]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                value[9]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                value[10]
                    .EnumerateArray()
                    .Select(Property)
                    .ToArray(),
                NullableText(value[11]),
                value[12]
                    .EnumerateArray()
                    .Select(path =>
                        (IReadOnlyList<string>)Array.AsReadOnly(
                            path
                                .EnumerateArray()
                                .Select(Text)

                                // WHY: Keep this eager materialization explicit instead of using a spread.
                                // ReSharper disable once UseCollectionExpression
                                .ToArray()))
                    .ToArray(),
                components);
        }

        private GraphKeyComponentDescriptor Component(
            JsonElement value,
            bool fixedDomain
        )
        {
            RequireArray(value, 8);
            var kind = Text(value[3]);
            var property = OptionalProperty(value[4]);
            var literal = Constant(value[5]);
            var type = Resolve(value[2]);

            // WHY: Fixed dependency domains borrow the existing mapped fixed constant. The
            // ordinary literal grammar stays closed to primitives and does not admit arbitrary objects.
            var existingFixed = fixedDomain
                && _fixedInstance is { } fixedKey
                && literal is not null
                && type == fixedKey.ValueType
                && literal.ValueType == type
                && FixedInstanceComparer()
                    .Equals(literal.Value, fixedKey.Value)
                && value[1]
                    .GetArrayLength()
                == 0;

            if (kind is not ("p" or "v")
                || kind == "p" != property is not null
                || kind == "v" != literal is not null
                || (literal is not null
                    && !existingFixed
                    && !GraphKeyExpressionShape.IsLiteral(Expression.Constant(literal.Value, type))))
            {
                throw Invalid("A canonical component tag, scalar or mapped alternative is invalid.");
            }

            var native = NativeValue(value[6], out var privateAnchor);

            if (existingFixed)
            {
                literal = _fixedInstance;
            }

            if ((kind == "p" && native is not null)
                || (kind == "v"
                    && _native is not null
                    && (native?.Mapping is not { } mapping
                        || (mapping.Converter?.ModelClrType ?? mapping.ClrType) != type
                        || !StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreType, native.ColumnType))))
            {
                throw Invalid("A canonical component differs from its qualified native scalar alternative.");
            }

            var component = new GraphKeyComponentDescriptor(
                value[0]
                    .GetInt32(),
                value[1]
                    .EnumerateArray()
                    .Select(Text)
                    .ToArray(),
                type,
                property,
                literal,
                native,
                Comparison(value[7], property));

            if (privateAnchor is not null)
            {
                if (existingFixed)
                {
                    var name = GraphConstraintReconciler.ProofEntityName(_identity!, null);

                    if (_privateDeclarations is not { } declarations
                        || !declarations.TryGetValue(name, out var declaration)
                        || !ReferenceEquals(
                            privateAnchor,
                            GraphPrivateProofSchema.NativeAnchor(
                                _model,
                                _identity!,
                                null,
                                declaration.Storage,
                                "GraphAddress0")))
                    {
                        throw Invalid("A fixed private literal anchor differs from its existing instance address.");
                    }
                }
                else
                {
                    (_literalAnchorBindings ??=
                            new Dictionary<GraphKeyComponentDescriptor, IProperty>(ReferenceEqualityComparer.Instance))
                        .Add(component, privateAnchor);
                }
            }

            return component;
        }

        /// <summary>
        /// Resolves the exact existing fixed instance address, never an arbitrary CLR comparison fallback.
        /// </summary>
        private ValueComparer FixedInstanceComparer()
        {
            if (_fixedComparer is { } existing)
            {
                return existing;
            }

            if (_fixedInstance is null
                || _identity is null)
            {
                throw Invalid("The fixed domain lacks its actual mapped instance key authority.");
            }

            _fixedComparer = GraphModelDescriptor.FixedInstanceComparer(
                _model,
                _identity,
                _fixedInstance.ValueType,
                _native?.FixedInstanceKey);

            return _fixedComparer;
        }

        private GraphKeyComparisonDescriptor? Comparison(
            JsonElement value,
            GraphPropertyDescriptor? property
        )
        {
            if (IsNull(value))
            {
                return null;
            }

            RequireArray(value, 5);

            if (property is null)
            {
                throw Invalid("An explicit graph-key comparison requires its actual mapped property.");
            }

            return new GraphKeyComparisonDescriptor(
                EnumValue<GraphKeyComparisonChannel>(value[0]),
                Property(value[1]),
                Resolve(value[2]),
                Lambda(value[3]) ?? throw Invalid("An explicit comparison omits its equality expression."),
                Lambda(value[4]) ?? throw Invalid("An explicit comparison omits its hash expression."));
        }
    }
}
