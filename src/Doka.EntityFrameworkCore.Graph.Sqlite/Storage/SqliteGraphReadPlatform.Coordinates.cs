namespace Doka.EntityFrameworkCore.Graph.Sqlite;

internal sealed partial class SqliteGraphReadPlatform
{
    /// <summary>Applies SQLite's ordered declared-type affinity rules to a column type name.</summary>
    /// <remarks>https://www.sqlite.org/datatype3.html#determination_of_column_affinity</remarks>
    internal static string Affinity(
        string? type
    )
    {
        var normalized = NormalizeAscii(type ?? string.Empty);

        return true switch
        {
            _ when normalized.Contains("INT", StringComparison.Ordinal) => "sqlite:INTEGER",
            _ when normalized.Contains("CHAR", StringComparison.Ordinal)
                || normalized.Contains("CLOB", StringComparison.Ordinal)
                || normalized.Contains("TEXT", StringComparison.Ordinal) => "sqlite:TEXT",
            _ when normalized.Length == 0 || normalized.Contains("BLOB", StringComparison.Ordinal) => "sqlite:BLOB",
            _ when normalized.Contains("REAL", StringComparison.Ordinal)
                || normalized.Contains("FLOA", StringComparison.Ordinal)
                || normalized.Contains("DOUB", StringComparison.Ordinal) => "sqlite:REAL",
            _ => "sqlite:NUMERIC",
        };
    }

    private static string NormalizeAscii(
        string name
    ) => string.Create(
        name.Length,
        name,
        static (characters, source) =>
        {
            // WHY: SQLite compares collation identifiers using ASCII folding; Unicode
            // OrdinalIgnoreCase could equate names that its actual registry distinguishes.
            for (var index = 0; index < characters.Length; index++)
            {
                var value = source[index];
                characters[index] = value is >= 'a' and <= 'z'
                    ? (char)(value - ('a' - 'A'))
                    : value;
            }
        });

    private sealed partial class Session
    {
        protected override ValueTask<GraphRelationalCoordinateFacts> CaptureNativeCoordinateAsync(
            IProperty property,
            CancellationToken cancellationToken
        )
        {
            Validate(Execution, cancellationToken);
            var native = (SqliteConnection)Lease.NativeConnection;
            var handle = native.Handle ?? throw DomainConflict();
            var mapping = property.GetRelationalTypeMapping();
            var addresses = ColumnAddresses(property);
            GraphRelationalCoordinateFacts? result = null;

            // WHY: Compare native facts at each stored column address in its existing index order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < addresses.Count; index++)
            {
                var address = addresses[index];
                var code = raw.sqlite3_table_column_metadata(
                    handle,
                    "main",
                    address.Table,
                    address.Column,
                    out var type,
                    out var collation,
                    out _,
                    out _,
                    out _);

                if (code != raw.SQLITE_OK
                    || Affinity(type) != Affinity(mapping.StoreType))
                {
                    throw DomainConflict();
                }

                // WHY: SQLite's column pragma does not expose collation and CREATE TABLE AS resets
                // it to BINARY. The genuine native metadata API supplies the actual declared domain.
                var observed = new GraphRelationalCoordinateFacts(
                    MappedValue(mapping, collation),
                    Affinity(type),
                    NormalizeAscii(collation));

                if (result is not null
                    && (result.EqualityFamily != observed.EqualityFamily
                        || result.CollationIdentity != observed.CollationIdentity))
                {
                    throw DomainConflict();
                }

                result ??= observed;
            }

            Validate(Execution, cancellationToken);

            return ValueTask.FromResult(result ?? throw DomainConflict());
        }

        protected override Task ValidateDeclaredCoordinateAsync(
            GraphPropertyDescriptor declaration,
            GraphRelationalCoordinateFacts actual,
            CancellationToken cancellationToken
        )
        {
            Validate(Execution, cancellationToken);

            // WHY: Validate every declared native facet directly from its ordered mapped list.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < declaration.NativeFacts.Count; index++)
            {
                if (declaration.NativeFacts[index].Collation is { } expected
                    && (actual.Value.Collation is not { } observed || !SameAsciiIdentifier(expected, observed)))
                {
                    throw DomainConflict();
                }
            }

            return Task.CompletedTask;
        }

        protected override ValueTask<GraphRelationalCoordinateFacts> CaptureVirtualCoordinateAsync(
            GraphKeyComponentDescriptor component,
            CancellationToken cancellationToken
        )
        {
            Validate(Execution, cancellationToken);
            var mapping = component.NativeMapping ?? throw DomainConflict();
            var collation = component.NativeValue?.Collation ?? "BINARY";

            return ValueTask.FromResult(
                new GraphRelationalCoordinateFacts(
                    MappedValue(mapping, collation),
                    Affinity(mapping.StoreType),
                    NormalizeAscii(collation)));
        }
    }
}
