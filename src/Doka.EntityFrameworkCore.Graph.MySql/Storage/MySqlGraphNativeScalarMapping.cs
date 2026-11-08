using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds an observed native carrier without reapplying its property's Host model converter.</summary>
internal static class MySqlGraphNativeScalarMapping
{
    /// <summary>Copies the actual origin's store facets for its qualified native wire representation.</summary>
    internal static RelationalTypeMapping Create(
        IProperty property,
        Type actualWireType
    )
    {
        var mapping = property.GetRelationalTypeMapping();

        return Type.GetTypeCode(actualWireType) switch
        {
            TypeCode.SByte => Create<sbyte>(mapping, DbType.SByte),
            TypeCode.Byte => Create<byte>(mapping, DbType.Byte),
            TypeCode.Int16 => Create<short>(mapping, DbType.Int16),
            TypeCode.UInt16 => Create<ushort>(mapping, DbType.UInt16),
            TypeCode.Int32 => Create<int>(mapping, DbType.Int32),
            TypeCode.UInt32 => Create<uint>(mapping, DbType.UInt32),
            TypeCode.Int64 => Create<long>(mapping, DbType.Int64),
            TypeCode.UInt64 => Create<ulong>(mapping, DbType.UInt64),
            TypeCode.Decimal => Create<decimal>(mapping, DbType.Decimal),
            TypeCode.Single => Create<float>(mapping, DbType.Single),
            TypeCode.Double => Create<double>(mapping, DbType.Double),
            TypeCode.DateTime => Create<DateTime>(mapping, DbType.DateTime),
            TypeCode.String => Create<string>(mapping, mapping.DbType ?? DbType.String),
            _ when actualWireType == typeof(byte[]) => Create<byte[]>(mapping, DbType.Binary),
            _ when actualWireType == typeof(Guid) => Create<Guid>(mapping, DbType.Guid),
            _ when actualWireType == typeof(TimeSpan) => Create<TimeSpan>(mapping, DbType.Time),
            // WHY: Object-coded native carriers were qualified above; these remaining codes have no wire mapping.
            TypeCode.Empty or TypeCode.Object or TypeCode.DBNull or TypeCode.Boolean or TypeCode.Char
                => throw UnsupportedCarrier(),
            _ => throw UnsupportedCarrier(),
        };
    }

    private static GraphQueryException UnsupportedCarrier() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "The actual native scalar is outside the closed provider carrier profile.");

    private static RelationalTypeMapping Create<T>(
        RelationalTypeMapping mapping,
        DbType dbType
    )
    {
        var comparer = mapping.ProviderValueComparer.Type == typeof(T)
            ? mapping.ProviderValueComparer
            : ValueComparer.CreateDefault<T>(true);

        return mapping.Clone(
            mappingInfo: new RelationalTypeMappingInfo(dbType: dbType),
            clrType: typeof(T),
            converter: new ValueConverter<T, T>(value => value, value => value),
            comparer: comparer,
            keyComparer: comparer,
            providerValueComparer: comparer);
    }
}
