namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNodeIndexReadSession
{
    private (string CharacterSet, string Collation)? _virtualText;

    protected override async ValueTask<GraphRelationalCoordinateFacts> CaptureNativeCoordinateAsync(
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        Validate(Execution, cancellationToken);
        var addresses = ColumnAddresses(property);
        var requested = addresses
            .Select(address => new MySqlGraphNativeColumnFacts.Address(
                address.Schema,
                address.Table,
                address.Column))
            .ToArray();

        var columns = _session.MutationOwner is { } owner
            ? await MySqlGraphNativeColumnFacts
                .ReadAsync(owner, requested, cancellationToken)
                .ConfigureAwait(false)
            : await MySqlGraphNativeColumnFacts
                .ReadAsync(_session, requested, cancellationToken)
                .ConfigureAwait(false);

        var mapping = property.GetRelationalTypeMapping();
        GraphRelationalCoordinateFacts? result = null;

        // WHY: Every physical column of one mapped coordinate must retain the same native equality domain.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < columns.Length; index++)
        {
            var column = columns[index];
            var table = StoreObjectIdentifier.Table(addresses[index].Table, addresses[index].Schema);

            if (!MySqlGraphNativeColumnFacts.MatchesMappedColumn(column, property, property.IsColumnNullable(table)))
            {
                throw DomainConflict();
            }

            var value = MappedValue(mapping, column.Collation) with
            {
                CharacterSet = column.CharacterSet is { } charset
                    ? new GraphNativeCharacterSetFacts(MySqlGraphIdentityFacts.CharacterSet, charset)
                    : null,
            };

            var observed = new GraphRelationalCoordinateFacts(
                value,
                Family(column.DataType),
                column.Collation?.ToUpperInvariant());

            if (result is not null
                && (result.EqualityFamily != observed.EqualityFamily
                    || result.CollationIdentity != observed.CollationIdentity))
            {
                throw DomainConflict();
            }

            result ??= observed;
        }

        Validate(Execution, cancellationToken);

        return result ?? throw DomainConflict();
    }

    protected override Task ValidateDeclaredCoordinateAsync(
        GraphPropertyDescriptor declaration,
        GraphRelationalCoordinateFacts actual,
        CancellationToken cancellationToken
    )
    {
        Validate(Execution, cancellationToken);

        // WHY: Actual source equality must satisfy every explicitly captured charset and collation declaration.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < declaration.NativeFacts.Count; index++)
        {
            var expected = declaration.NativeFacts[index];

            if ((expected.Collation is { } collation
                    && !StringComparer.OrdinalIgnoreCase.Equals(collation, actual.Value.Collation))
                || (expected.CharacterSet is { } characterSet
                    && !StringComparer.OrdinalIgnoreCase.Equals(characterSet.Value, actual.Value.CharacterSet?.Value)))
            {
                throw DomainConflict();
            }
        }

        return Task.CompletedTask;
    }

    protected override async ValueTask<GraphRelationalCoordinateFacts> CaptureVirtualCoordinateAsync(
        GraphKeyComponentDescriptor component,
        CancellationToken cancellationToken
    )
    {
        Validate(Execution, cancellationToken);
        var mapping = component.NativeMapping ?? throw DomainConflict();
        var value = component.NativeValue ?? MappedValue(mapping, null);
        var family = Family(MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping));

        if (family is "mysql:text"
            && (value.Collation is null || value.CharacterSet is null))
        {
            var text = await VirtualTextAsync(cancellationToken)
                .ConfigureAwait(false);

            value = value with
            {
                Collation = text.Collation,
                CharacterSet = new GraphNativeCharacterSetFacts(
                    MySqlGraphIdentityFacts.CharacterSet,
                    text.CharacterSet),
            };
        }

        return new GraphRelationalCoordinateFacts(value, family, value.Collation?.ToUpperInvariant());
    }

    private async ValueTask<(string CharacterSet, string Collation)> VirtualTextAsync(
        CancellationToken cancellationToken
    )
    {
        if (_virtualText is { } known)
        {
            return known;
        }

        var owner = _session.MutationOwner is { } scope
            ? new MySqlGraphNativeMetadataReader(scope)
            : new MySqlGraphNativeMetadataReader(_session);

        RelationalDataReader? reader = null;
        Exception? failure = null;
        (string CharacterSet, string Collation) result = default;

        try
        {
            var dispatched = await owner
                .ReadAsync(
                    "SELECT @@character_set_connection, @@collation_connection",
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw DomainConflict();
            }

            result = (native.GetString(0), native.GetString(1));

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw DomainConflict();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await owner
                .DisposeAsync(reader, failure)
                .ConfigureAwait(false));

        Validate(Execution, cancellationToken);
        _virtualText = result;

        return result;
    }

    private static string Family(
        string dataType
    ) => dataType.ToLowerInvariant() switch
    {
        "char" or "varchar" or "tinytext" or "text" or "mediumtext" or "longtext" or "enum" or "set" => "mysql:text",
        "binary" or "varbinary" or "tinyblob" or "blob" or "mediumblob" or "longblob" => "mysql:binary",
        "tinyint" or "smallint" or "mediumint" or "int" or "integer" or "bigint" or "bool" or "boolean" =>
            "mysql:integer",
        "numeric" or "decimal" => "mysql:decimal",
        var scalar => "mysql:" + scalar,
    };
}
