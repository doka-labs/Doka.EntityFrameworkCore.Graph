namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationInputStage
{
    private HashSet<string>? _physicalIndexes;

    /// <inheritdoc />
    internal override async ValueTask<bool> ContainsPhysicalAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        CancellationToken cancellationToken
    ) => await FindPhysicalOrdinalCoreAsync(
            definition,
            point,
            locator,
            seal: true,
            cancellationToken: cancellationToken)
        .ConfigureAwait(false) is not null;

    /// <inheritdoc />
    internal override async ValueTask<long?> FindPhysicalOrdinalAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        CancellationToken cancellationToken
    )
    {
        var ordinal = await FindPhysicalOrdinalCoreAsync(
                definition,
                point,
                locator,
                seal: true,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (ordinal is <= 0)
        {
            throw Invalid("A staged physical identity returned an invalid native insertion ordinal.");
        }

        // WHY: Native tables use positive ROW_NUMBER ordinals; managed consumers and ReadAsync
        // use zero-based positions. Attribution must cross that boundary exactly once.
        return ordinal is { } native
            ? checked(native - 1)
            : null;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <inheritdoc />
    internal override async ValueTask<bool> AppendUniquePhysicalAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        object?[] values,
        CancellationToken cancellationToken
    )
    {
        if (await FindPhysicalOrdinalCoreAsync(
                definition,
                point,
                locator,
                seal: false,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false) is not null)
        {
            return false;
        }

        // WHY: The stage is private to this serialized operation. Its indexed native identity
        // check avoids one comparison roundtrip for every earlier incident in a high-degree node.
        await AppendAsync(values, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    private async ValueTask<long?> FindPhysicalOrdinalCoreAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        bool seal,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        await ForceDatabaseAsync(cancellationToken, seal)
            .ConfigureAwait(false);

        DbCommand? command = null;
        Exception? failure = null;
        long? found = null;

        try
        {
            command = _lease.CreateCommand(string.Empty, cancellationToken);
            var predicate = await PhysicalPredicateAsync(command, definition, point, locator, cancellationToken)
                .ConfigureAwait(false);

            await EnsurePhysicalIndexAsync(locator, cancellationToken)
                .ConfigureAwait(false);

            command.CommandText = $$"""SELECT MIN({{_ordinal}}) FROM {{_table}} WHERE {{predicate}}""";
            var value = await command
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);

            found = value is null or DBNull
                ? null
                : Convert.ToInt64(value, CultureInfo.InvariantCulture);

            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false));

        return found;
    }

    /// <inheritdoc />
    internal override async Task MarkPhysicalHandledAsync(
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        int handledColumn,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        await ForceDatabaseAsync(cancellationToken)
            .ConfigureAwait(false);

        if ((uint)handledColumn >= (uint)_columns.Count
            || _columns[handledColumn].Mapping.ClrType != typeof(long))
        {
            throw Invalid("A handled flag requires its explicitly declared native Int64 cell.");
        }

        DbCommand? command = null;
        Exception? failure = null;

        try
        {
            command = _lease.CreateCommand(string.Empty, cancellationToken);
            var predicate = await PhysicalPredicateAsync(command, definition, point, locator, cancellationToken)
                .ConfigureAwait(false);

            await EnsurePhysicalIndexAsync(locator, cancellationToken)
                .ConfigureAwait(false);

            var slot = _sql.GenerateParameterName("dg_input_handled");
            command.Parameters.Add(
                _columns[handledColumn]
                    .Mapping
                    .CreateParameter(command, slot, 1L, false));

            command.CommandText = $$"""
                UPDATE {{_table}} SET {{_sql.DelimitIdentifier(_columns[handledColumn].Name)}} = {{slot}}
                WHERE {{predicate}}
                """;

            _ = await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false));
    }

    private async ValueTask<string> PhysicalPredicateAsync(
        DbCommand command,
        GraphModelDescriptor definition,
        GraphRelationalMutationRow point,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        CancellationToken cancellationToken
    )
    {
        var key = point.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("A staged physical match requires the complete actual primary locator.");

        if (locator.Count != key.Count
            || _session is not GraphRelationalOwnedReadSession native)
        {
            throw Invalid("A staged physical match requires its exact native physical coordinate authority.");
        }

        var seen = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);
        var parts = new string[locator.Count];

        for (var index = 0; index < locator.Count; index++)
        {
            var (ordinal, property) = locator[index];

            if ((uint)ordinal >= (uint)_columns.Count
                || !key.Contains(property)
                || !seen.Add(property))
            {
                throw Invalid("A staged physical match contains an invalid or repeated primary coordinate.");
            }

            var column = _columns[ordinal];

            if (column.Source is not { } origin
                || column.Property is not { } original
                || column.NativeFacts is not { } captured)
            {
                throw Invalid("A staged physical coordinate has no observed native source domain.");
            }

            var correspondence = GraphRelationalPhysicalIdentity.Correspondence(origin, point.Source);

            if (correspondence is null
                || correspondence.All(pair => !(ReferenceEquals(pair.First, original)
                    && ReferenceEquals(pair.Second, property))))
            {
                throw Invalid("A staged primary coordinate belongs to another actual physical locator.");
            }

            var actual = await native
                .CapturePhysicalCoordinateAsync(definition, property, cancellationToken)
                .ConfigureAwait(false);

            if (actual.EqualityFamily != captured.EqualityFamily
                || actual.CollationIdentity != captured.CollationIdentity)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "A staged physical match lost its observed native comparison domain.");
            }

            var field = _sql.DelimitIdentifier(column.Name);
            var value = point.Value(property);

            if (value is null)
            {
                parts[index] = $$"""{{field}} IS NULL""";

                continue;
            }

            var slot = _sql.GenerateParameterName("dg_input_pk_" + index.ToString(CultureInfo.InvariantCulture));
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        slot,
                        value,
                        property.IsNullable));

            // WHY: The copied native PK column owns equality even if the LIVE row was deleted.
            // A managed comparer or a live-table existence join would change OLD membership.
            parts[index] = $$"""{{field}} = {{slot}}""";
        }

        return string.Join(" AND ", parts);
    }

    private async Task EnsurePhysicalIndexAsync(
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        CancellationToken cancellationToken
    )
    {
        var fields = locator
            .Select(pair => _sql.DelimitIdentifier(_columns[pair.ColumnOrdinal].Name))
            .ToArray();

        var identity = string.Join(", ", fields);
        _physicalIndexes ??= new HashSet<string>(StringComparer.Ordinal);

        if (_physicalIndexes.Contains(identity))
        {
            return;
        }

        DbCommand? command = null;
        Exception? failure = null;

        try
        {
            command = _lease.CreateCommand(
                $$"""
                CREATE INDEX {{_sql.DelimitIdentifier("dg_input_pk_" + Guid.NewGuid().ToString("N"))}}
                ON {{_table}} ({{identity}})
                """,
                cancellationToken);

            _ = await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            _physicalIndexes.Add(identity);
            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false));
    }
}
