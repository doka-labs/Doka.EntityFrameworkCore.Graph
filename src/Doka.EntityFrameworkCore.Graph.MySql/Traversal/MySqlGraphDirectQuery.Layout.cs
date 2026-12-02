namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectQuery
{
    /// <summary>Names only the fixed native wire projections consumed by the sealed reader.</summary>
    internal enum Carrier { Native, Int64, Text }

    /// <summary>Retains every physical column's origin separately from its final wire transport.</summary>
    internal sealed record Origin(
        IProperty Property,
        StoreObjectIdentifier Table,
        string Column,
        string ExpectedName,
        int Ordinal,
        Carrier Kind,
        Type WireType,
        RelationalTypeMapping TransportMapping,
        bool IsNullable
    );

    /// <summary>Describes one untransformed model slot without granting native operand authority.</summary>
    internal sealed record ModelOrigin(
        IProperty Property,
        string ExpectedName,
        int Ordinal,
        bool SqlNullable,
        Type ModelType
    );

    private sealed record RawLayout(
        Origin[] Origins,
        IProperty[] Properties,
        int[] UseOrdinals,
        IProperty[] Carriers
    )
    {
        internal static RawLayout Create(
            GraphSourceDescriptor source,
            IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
            IReadOnlyList<IProperty> selected
        )
        {
            var properties = selected
                .Concat(MySqlGraphSourceQuery.Locator(source))
                .Distinct()
                .ToArray();

            var table = SingleTable(source);
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<Origin> origins = [];
            List<IProperty> carriers = [];
            var useOrdinals = new int[properties.Length];

            for (var index = 0; index < properties.Length; index++)
            {
                var property = properties[index];
                var field = fields.SingleOrDefault(value => ReferenceEquals(value.Origin, property))
                    ?? throw Invalid("A native source projection lacks its exact consumed query-only carrier.");

                var column = property.GetColumnName(table)
                    ?? throw Invalid("A native source projection lost its qualified physical column.");

                if (!columns.TryGetValue(column, out var ordinal))
                {
                    ordinal = origins.Count;
                    columns.Add(column, ordinal);
                    var (kind, wire) = Wire(property);
                    origins.Add(
                        new Origin(
                            property,
                            table,
                            column,
                            field.Carrier.Name,
                            ordinal,
                            kind,
                            wire,
                            MySqlGraphNativeScalarMapping.Create(property, wire),
                            property.IsColumnNullable(table)));

                    carriers.Add(field.Carrier);
                }

                useOrdinals[index] = ordinal;
            }

            return new RawLayout(
                origins

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                properties,
                useOrdinals,
                carriers

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }
    }
}
