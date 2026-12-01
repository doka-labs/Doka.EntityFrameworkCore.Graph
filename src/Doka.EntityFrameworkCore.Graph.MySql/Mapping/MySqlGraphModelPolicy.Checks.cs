namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphModelPolicy
{
    public string ComponentLiteralCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphConstantValue literal
    )
    {
        var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table)
            ?? throw Unsupported("A canonical literal predicate requires its actual physical destination.");

        var column = _sql.DelimitIdentifier(
            property.GetColumnName(table)
            ?? throw Unsupported("A canonical literal destination has no physical column."));

        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var providerValue = mapping.Converter is { } converter
            ? converter.ConvertToProvider(literal.Value)
            : literal.Value;

        var sqlLiteral = mapping.GenerateProviderValueSqlLiteral(providerValue);

        if (providerValue is string literalText
            && RequiresTextualCheck(literalText))
        {
            var facets = CaptureProperty(entity, property)
                .Single(facts => facts.TableName == table.Name
                    && facts.Schema == table.Schema);

            if (facets is { CharacterSet.Value: { } charset, Collation: { } collation })
            {
                return TextualCheckSql(column, literalText, charset, collation);
            }
        }

        return $$"""{{column}} IS NOT NULL AND {{column}} = {{CharacterConstant(sqlLiteral)}}""";
    }

    public IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
        GraphBoundAdjacency adjacency
    ) => MySqlGraphAdjacencyModelPolicy.Checks(adjacency, _typeMappings, _sql);

    public string? OwnerKindCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphKind kind
    )
    {
        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(entity)
            .Where(table => property.GetColumnName(table) is not null)
            .ToArray();

        var directed = KindLiteral(property, EdgeKind.Directed);
        var undirected = KindLiteral(property, EdgeKind.Undirected);

        if (tables.Length != 1
            || directed is null
            || undirected is null
            || directed == undirected)
        {
            return null;
        }

        var column = _sql.DelimitIdentifier(
            property.GetColumnName(tables[0])
            ?? throw Unsupported("An owner kind must map to a native column."));

        var predicate = kind switch
        {
            GraphKind.Directed => $$"""{{column}} = {{directed}}""",
            GraphKind.Undirected => $$"""{{column}} = {{undirected}}""",
            GraphKind.Mixed => $$"""{{column}} IN ({{directed}}, {{undirected}})""",
            _ => throw Unsupported("The owner kind rule is unknown."),
        };

        return $$"""{{column}} IS NOT NULL AND {{predicate}}""";
    }

    // WHY: MySQL requires the same size and sign for fixed precision types in a foreign key; both servers accept a
    // differing DECIMAL size or sign, but no row can then satisfy the constraint (measured on MySQL 8.4/9.7 and
    // MariaDB 12.3).
    // https://dev.mysql.com/doc/refman/8.4/en/create-table-foreign-keys.html
    public bool ForeignKeyColumnsMatch(
        IConventionProperty dependent,
        IConventionProperty principal
    )
    {
        var left = Mapping(dependent);
        var right = Mapping(principal);
        var scalar = MySqlGraphIdentityFacts.ScalarTypeNameBase(left);

        if (!StringComparer.OrdinalIgnoreCase.Equals(scalar, MySqlGraphIdentityFacts.ScalarTypeNameBase(right)))
        {
            return false;
        }

        if (scalar is not ("tinyint"
            or "smallint"
            or "mediumint"
            or "int"
            or "integer"
            or "bigint"
            or "decimal"
            or "numeric"))
        {
            return true;
        }

        return Unsigned(left) == Unsigned(right)
            && (scalar is not ("decimal" or "numeric")
                || ((left.Precision ?? 10) == (right.Precision ?? 10) && (left.Scale ?? 0) == (right.Scale ?? 0)));

        static bool Unsigned(
            RelationalTypeMapping mapping
        ) => mapping
            .StoreType
            .AsSpan()
            .TrimEnd()
            .EndsWith(" unsigned", StringComparison.OrdinalIgnoreCase);
    }

    public bool OwnerKindColumnsMatch(
        IConventionProperty owner,
        IConventionProperty principal,
        GraphConstantValue directed,
        GraphConstantValue undirected
    )
    {
        var child = Mapping(owner);
        var parent = Mapping(principal);
        GraphModelValidator.ValidateSelectedMapping(principal, parent);
        var childDirected = KindLiteral(owner, EdgeKind.Directed);
        var childUndirected = KindLiteral(owner, EdgeKind.Undirected);

        return childDirected is not null
            && childUndirected is not null
            && childDirected != childUndirected
            && StringComparer.OrdinalIgnoreCase.Equals(child.StoreTypeNameBase, parent.StoreTypeNameBase)
            && (child.Converter?.ProviderClrType ?? child.ClrType)
            == (parent.Converter?.ProviderClrType ?? parent.ClrType)
            && StringComparer.Ordinal.Equals(childDirected, parent.GenerateSqlLiteral(directed.Value))
            && StringComparer.Ordinal.Equals(childUndirected, parent.GenerateSqlLiteral(undirected.Value))
            && PropertyCollations(owner)
                .All(first => PropertyCollations(principal)
                    .All(second => StringComparer.OrdinalIgnoreCase.Equals(first, second)));
    }

    private static bool RequiresTextualCheck(
        string text
    )
    {
        // WHY: Stop scanning this literal at the first character that requires an escaped textual CHECK
        // representation.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is '\'' or '\\'
                || char.IsControl(text[index]))
            {
                return true;
            }
        }

        return false;
    }

    private static string TextualCheckSql(
        string column,
        string literalText,
        string charset,
        string collation
    )
    {
        if (charset
                .AsSpan()
                .IndexOfAnyExcept(
                    "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_".AsSpan())
            >= 0
            || collation
                .AsSpan()
                .IndexOfAnyExcept(
                    "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_".AsSpan())
            >= 0)
        {
            throw Unsupported("A mapped CHECK text domain requires closed native charset/collation tokens.");
        }

        // WHY: MySQL drops CHAR's USING clause when serializing CHECK and reparses quoted
        // constants differently under NO_BACKSLASH_ESCAPES. Explicit constant conversions retain
        // the bytes and the mapped comparison domain without casting the indexed destination.
        var hexadecimal = Convert.ToHexString(Encoding.UTF8.GetBytes(literalText));
        var sqlLiteral = $$"""CONVERT(X'{{hexadecimal}}' USING utf8mb4)""";

        if (!charset.Equals("utf8mb4", StringComparison.OrdinalIgnoreCase))
        {
            sqlLiteral = $$"""CONVERT({{sqlLiteral}} USING {{charset}})""";
        }

        return $$"""{{column}} IS NOT NULL AND {{column}} = {{sqlLiteral}} COLLATE {{collation}}""";
    }

    /// <summary>Rewrites an introduced hexadecimal literal as CHAR(... USING charset); other literals stay.</summary>
    private static string CharacterConstant(
        string sqlLiteral
    )
    {
        var separator = sqlLiteral.IndexOf(' ');

        if (separator <= 1
            || sqlLiteral.Length < separator + 4
            || sqlLiteral[0] != '_'
            || sqlLiteral[^1] != '\''
            || !sqlLiteral
                .AsSpan(separator + 1)
                .StartsWith("X'", StringComparison.OrdinalIgnoreCase)
            || sqlLiteral
                .AsSpan(1, separator - 1)
                .IndexOfAnyExcept(
                    "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_".AsSpan())
            >= 0
            || sqlLiteral
                .AsSpan(separator + 3, sqlLiteral.Length - separator - 4)
                .IndexOfAnyExcept("0123456789ABCDEFabcdef".AsSpan())
            >= 0
            || ((sqlLiteral.Length - separator - 4) & 1) != 0)
        {
            return sqlLiteral;
        }

        // WHY: CHAR preserves the emitted bytes and literal coercibility through CHECK serialization.
        // A stronger charset cast can change or reject the column's actual comparison domain.
        var hexadecimal = sqlLiteral.AsSpan(separator + 3, sqlLiteral.Length - separator - 4);
        var constant = new StringBuilder("CHAR(");

        if (hexadecimal.Length == 0)
        {
            constant.Append("NULL");
        }
        else
        {
            for (var offset = 0; offset < hexadecimal.Length; offset += 2)
            {
                if (offset > 0)
                {
                    constant.Append(',');
                }

                var value = byte.Parse(
                    hexadecimal.Slice(offset, 2),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture);

                constant.Append(value.ToString(CultureInfo.InvariantCulture));
            }
        }

        return constant
            .Append(" USING ")
            .Append(sqlLiteral, 1, separator - 1)
            .Append(')')
            .ToString();
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private string? KindLiteral(
        IConventionProperty property,
        EdgeKind kind
    )
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        object value;

        if (type.IsAssignableFrom(typeof(EdgeKind)))
        {
            value = kind;
        }
        else if (type.IsEnum)
        {
            value = Enum.ToObject(type, (int)kind);
        }
        else if (Type.GetTypeCode(type) is TypeCode.Byte
            or TypeCode.SByte
            or TypeCode.Int16
            or TypeCode.UInt16
            or TypeCode.Int32
            or TypeCode.UInt32
            or TypeCode.Int64
            or TypeCode.UInt64)
        {
            value = Convert.ChangeType((int)kind, type, CultureInfo.InvariantCulture);
        }
        else
        {
            return null;
        }

        // WHY: GenerateSqlLiteral applies the real property's converter; no entity getter or sample key is invoked.
        var mapping = Mapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var literal = mapping.GenerateSqlLiteral(value);

        return StringComparer.OrdinalIgnoreCase.Equals(literal, "NULL")
            ? null
            : literal;
    }
}
