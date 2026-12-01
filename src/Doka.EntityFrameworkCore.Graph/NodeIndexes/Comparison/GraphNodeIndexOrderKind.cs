namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a native scalar order whose managed implementation has been qualified.</summary>
internal enum GraphNodeIndexOrderKind
{
    Unsupported,
    Scalar,
    PostgreSqlFloatingPoint,
    Binary,
    SqlServerBinary,
    CanonicalGuid,
    SqlServerGuid,
    SqliteBinaryUtf8,
    SqliteBinaryUtf16LittleEndian,
    SqliteBinaryUtf16BigEndian,
    SqliteNoCase,
    SqliteRightTrim,
    CanonicalText,
}
