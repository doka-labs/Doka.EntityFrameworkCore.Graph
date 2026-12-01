namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal sealed partial class GraphRelationalDbMutationStore
{
    internal override async ValueTask<bool> MatchAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> claims,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        var table = Table(row.Source);
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var address = table.Match(command, table.AddressValues(row));
        var desired = table.Match(command, claims);
        command.CommandText = $$"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM {{table.Address}}
            WHERE ({{address}})
            AND ({{desired}}))
            THEN 1
            ELSE 0 END
            """;

        var result = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return result is not null and not DBNull && Convert.ToInt64(result, CultureInfo.InvariantCulture) == 1;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal override async ValueTask<IReadOnlyDictionary<IProperty, object?>> InsertAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyList<IProperty> returningProperties,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(source);
        RequireProtection();
        if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge
            && Binding.Descriptor.Sources.Any(actual => ReferenceEquals(actual, source))
            && Binding.Descriptor.Adjacency is not null)
        {
            await GraphRelationalAdjacencyState
                .PrepareInsertAsync(this, cancellationToken)
                .ConfigureAwait(false);
        }

        var table = Table(source);
        var returning = Returning(table, returningProperties);

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var (columns, slots) = BindInsert(table, command, values);

        var outputColumns = new (string Column, string StoreType)[returning.Length];

        for (var index = 0; index < returning.Length; index++)
        {
            var property = returning[index];
            var declaration = property.GetRelationalTypeMapping()
                .StoreType;

            if (_dialect.RequiresPhysicalOutputDomain)
            {
                var facts = await _session
                    .CapturePhysicalCoordinateAsync(
                        Binding.Descriptor,
                        property,
                        cancellationToken)
                    .ConfigureAwait(false);

                declaration = OutputDeclaration(facts.Value);
            }

            outputColumns[index] = (table.Column(property), declaration);
        }

        command.CommandText = _dialect.InsertReturningSql(table.Address, columns, slots, outputColumns);
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        UnverifiedDispatch = true;
        var output = new Dictionary<IProperty, object?>(returning.Length);

        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (reader.ConfigureAwait(false))
        {
            if (reader.FieldCount != returning.Length
                || !await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A native generated insertion omitted its complete requested output.");
            }

            for (var index = 0; index < returning.Length; index++)
            {
                output.Add(returning[index], GraphRelationalMappedReader.ReadValue(reader, index, returning[index]));
            }

            if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await reader
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("One native insertion returned multiple or unexpected physical outputs.");
            }
        }

        Validate(cancellationToken);
        var locator = table.Locator.ToDictionary(property => property, property => output[property]);
        await CaptureBeforeAsync(source, locator, null, cancellationToken)
            .ConfigureAwait(false);

        UnverifiedDispatch = false;

        // WHY: RETURNING/OUTPUT can precede an AFTER trigger. Validate the actual stored locator
        // before publishing a reference; a moved or removed identity is not a usable insertion receipt.
        if (!await PhysicalMatchAsync(source, locator, null, false, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invariant("The inserted native output does not identify its actual stored physical row.");
        }

        return output;
    }

    private static IProperty[] Returning(
        GraphRelationalMutationTable table,
        IReadOnlyList<IProperty> returningProperties
    ) => table
        .Locator
        .Concat(returningProperties)
        .Distinct()
        .ToArray();

    // WHY: Inserted values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static (List<string> Columns, List<string> Slots) BindInsert(
        GraphRelationalMutationTable table,
        DbCommand command,
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var columns = new List<string>(values.Count);
        var slots = new List<string>(values.Count);

        foreach (var pair in values)
        {
            columns.Add(table.Column(pair.Key));
            slots.Add(table.Bind(command, pair.Key, pair.Value));
        }

        return (columns, slots);
    }

    private string OutputDeclaration(
        GraphNativeValueFacts facts
    )
    {
        if (facts.ProviderClrType == typeof(string)
            && facts.Collation is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Native generated text output requires the actual physical collation and codepage.");
        }

        // WHY: OUTPUT INTO variables otherwise inherit the database default codepage.
        // A qualified physical varchar can contain values that that unrelated default loses.
        return $$"""
            {{_dialect.ImageColumnType(facts)}}{{
                ReadPlatform.WorkspaceDialect.CollationSql(
                    facts,
                    Binding.Context.GetService<ISqlGenerationHelper>())
            }}
            """;
    }

    internal override async ValueTask<int> UpdateAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        RequireProtection();

        if (values.Count == 0)
        {
            return 0;
        }

        await PrepareBeforeAsync(row, cancellationToken)
            .ConfigureAwait(false);

        var table = Table(row.Source);
        var locator = table.AddressValues(row);
        await CaptureWriteBeforeAsync(row, locator, values.Keys.ToArray(), cancellationToken)
            .ConfigureAwait(false);

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var assignments = new List<string>(values.Count);

        // WHY: Bind dictionary values to native parameters while constructing the corresponding assignment clauses.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var pair in values)
        {
            assignments.Add(
                $$"""
                {{table.Column(pair.Key)}} = {{table.Bind(command, pair.Key, pair.Value)}}
                """);
        }

        command.CommandText = _dialect.UpdateCountSql(
            table.Address,
            string.Join(", ", assignments),
            table.Match(command, locator));

        return await ExecuteEffectCountAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask<int> DeleteAsync(
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        RequireProtection();
        await PrepareBeforeAsync(row, cancellationToken, deleting: true)
            .ConfigureAwait(false);

        await GraphRelationalVersions
            .PrepareDeleteAsync(this, row, cancellationToken)
            .ConfigureAwait(false);

        var table = Table(row.Source);
        var locator = table.AddressValues(row);
        await CaptureBeforeAsync(row.Source, locator, row.Values, cancellationToken)
            .ConfigureAwait(false);

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = _dialect.DeleteCountSql(table.Address, table.Match(command, locator));

        return await ExecuteEffectCountAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<int> ExecuteEffectCountAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        UnverifiedDispatch = true;
        var count = 0;
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (reader.ConfigureAwait(false))
        {
            if (reader.FieldCount != 1)
            {
                throw Invariant("A native mutation changed its qualified affected-row output layout.");
            }

// WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not block; the
// async overload would only add a state machine per cell.
// https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync

            if (_dialect.HasScalarAffectedCount)
            {
                if (!await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || reader.IsDBNull(0))
                {
                    throw Invariant("A native mutation omitted its actual affected-row count.");
                }

                count = checked((int)Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture));

                if (count < 0
                    || await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Invariant("A native mutation returned an invalid affected-row count.");
                }
            }
            else
            {
                while (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    count = checked(count + 1);
                    Validate(cancellationToken);
                }
            }

            if (await reader
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("A native mutation returned an unexpected result after its affected-row output.");
            }
        }

        Validate(cancellationToken);
        UnverifiedDispatch = false;

        return count;
    }
}
