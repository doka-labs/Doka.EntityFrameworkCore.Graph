namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphMutationTable
{
    /// <summary>
    /// Inserts explicitly supplied scalar columns on the same protected frame, recording possible dispatch.
    /// </summary>
    internal ValueTask<int> InsertAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        // WHY: A qualified shared-row read does not establish the physical effect of an original insertion.
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);
        var parameters = new List<MySqlGraphParameter>(values.Count);
        var columns = new List<string>(values.Count);
        var slots = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "insert" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            columns.Add(Column(property));
            slots.Add($$"""@{{name}}""");
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    property.IsNullable));
        }

        // WHY: A command can throw before its producer returns any handle. Keep dispatch history
        // on the existing boundary rather than relying on successful allocation or affected counts.
        protection.BeforeEffect();

        return MySqlGraphCommand.ExecuteAsync(
            protection.Frame.Lease,
            protection.Frame.Execution,
            $$"""
            INSERT INTO {{Address}} ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", slots)}})
            """,
            parameters,
            cancellationToken);
    }

    // WHY: Inserted values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Binds the insert and its returning or generated-locator readback for the actual server.</summary>
    private (IReadOnlyList<IProperty> Locator, List<MySqlGraphParameter> Parameters, string Sql) ReturningInsert(
        bool isMariaDb,
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);
        var locator = Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("Generated insertion requires an exact physical output locator.");

        var parameters = new List<MySqlGraphParameter>(values.Count);
        var columns = new List<string>(values.Count);
        var slots = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "insert" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            columns.Add(Column(property));
            slots.Add($$"""@{{name}}""");
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    property.IsNullable));
        }

        var insert = $$"""
            INSERT INTO {{Address}} ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", slots)}})
            """;

        var selection = string.Join(", ", locator.Select(property => Column(property)));
        var sql = isMariaDb
            ? $$"""{{insert}} RETURNING {{selection}}"""
            : MySqlGeneratedLocatorSql(insert, selection, locator, values, parameters);

        return (locator, parameters, sql);
    }

    // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static void ReadLocator(
        MySqlDataReader native,
        IReadOnlyList<IProperty> locator,
        Dictionary<IProperty, object?> output
    )
    {
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];
            output.Add(
                property,
                MySqlGraphProjection.Snapshot(
                    property,
                    MySqlGraphValueReader.ReadValue(native, index, property.GetRelationalTypeMapping())));
        }
    }

    /// <summary>Captures the exact native output locator of a single independent generated insertion.</summary>
    internal async ValueTask<IReadOnlyDictionary<IProperty, object?>> InsertReturningAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        var runtime = await protection
            .Frame
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var (locator, parameters, sql) = ReturningInsert(runtime.IsMariaDb, values);

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var output = new Dictionary<IProperty, object?>(locator.Count);

        try
        {
            protection.BeforeEffect();
            var returned = await MySqlGraphCommand
                .ReadMappedNativeAsync(
                    protection.Frame,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = returned.Reader;
            var native = returned.NativeReader
                ?? throw Invariant(
                    "Generated insertion has no genuine nonsuppressed native returning reader.");

            if (native.FieldCount != locator.Count)
            {
                throw Invariant("Generated insertion returned a different physical locator layout.");
            }

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("Native generated insertion returned no physical output.");
            }

            protection.Frame.Execution.AcquireTransition();
            ReadLocator(native, locator, output);

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("A single generated insertion returned multiple originals.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return output;
    }
}
