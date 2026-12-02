namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
    private async ValueTask<DatabaseImage> CreateDatabaseImageAsync(
        DatabaseImageScope scope,
        CancellationToken cancellationToken
    )
    {
        var table = Table(scope.Source);
        var properties = ImageProperties(scope, table);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var workspace = ReadPlatform.WorkspaceDialect;
        var suffix = Guid
            .NewGuid()
            .ToString("N");

        var before = sql.DelimitIdentifier(workspace.TemporaryName("dg_before_" + suffix));
        var current = sql.DelimitIdentifier(workspace.TemporaryName("dg_current_" + suffix));
        var columns = new string[properties.Length];
        var declarations = new string[properties.Length];

        for (var index = 0; index < properties.Length; index++)
        {
            columns[index] = sql.DelimitIdentifier("c" + index.ToString(CultureInfo.InvariantCulture));
            var facts = await _session
                .CapturePhysicalCoordinateAsync(
                    Binding.Descriptor,
                    properties[index],
                    cancellationToken)
                .ConfigureAwait(false);

            declarations[index] = $$"""
                {{columns[index]}} {{_dialect.ImageColumnType(facts.Value)}}{{
                    workspace.CollationSql(facts.Value, sql)
                }} NULL
                """;
        }

        var image = new DatabaseImage(
            this,
            scope,
            properties,
            columns,
            before,
            current,
            Execution);

        _owner._databaseImages.Add(image);

        await CreateImageObjectAsync(
                workspace.CreateTemporaryTableSql(before, string.Join(", ", declarations)),
                () => image.BeforeCreated = true,
                cancellationToken)
            .ConfigureAwait(false);

        await CreateImageObjectAsync(
                workspace.CreateTemporaryTableSql(current, string.Join(", ", declarations)),
                () => image.CurrentCreated = true,
                cancellationToken)
            .ConfigureAwait(false);

        var indexColumns = LocatorColumns(table, properties, columns);
        await CommandAsync(
                $$"""
                CREATE INDEX {{sql.DelimitIdentifier("dg_before_pk_" + suffix)}}
                ON {{before}} ({{indexColumns}})
                """,
                cancellationToken)
            .ConfigureAwait(false);

        await CommandAsync(
                $$"""
                CREATE INDEX {{sql.DelimitIdentifier("dg_current_pk_" + suffix)}}
                ON {{current}} ({{indexColumns}})
                """,
                cancellationToken)
            .ConfigureAwait(false);

        await PrepareImageScopeAsync(image, cancellationToken)
            .ConfigureAwait(false);

        return image;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async Task FillDatabaseImageAsync(
        DatabaseImage image,
        string destination,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        if (image.OwnerTable is not null)
        {
            await FillOwnedDatabaseImageAsync(image, destination, cleanup, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        var root = image.Root ?? throw Invariant("A native database image omitted its prepared source query.");
        var row = Expression.Parameter(root.ElementType, "databaseImage");
        var values = Expression.NewArrayInit(
            typeof(object),
            image.Properties.Select(property =>
                Expression.Convert(GraphRelationalProjection.Property(row, property), typeof(object))));

        var projected = GraphRelationalSourceQuery.Select<object?[]>(root, Expression.Lambda(values, row));
        var command = projected.CreateDbCommand();
        await using var commandDisposal = command.ConfigureAwait(false);

        if (!ReferenceEquals(command.Connection, Lease.NativeConnection))
        {
            throw Invariant("A database image projection left its captured native connection.");
        }

        command.Transaction = Lease.NativeTransaction;
        command.CommandText = $$"""
            INSERT INTO {{destination}} ({{string.Join(", ", image.Columns)}}) {{command.CommandText}}
            """;

        if (cleanup)
        {
            Lease.ValidateWitness(cancellationToken);
        }
        else
        {
            Validate(cancellationToken);
        }

        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Lease.ValidateWitness(cancellationToken);
    }

    private async Task CreateImageObjectAsync(
        string sql,
        Action created,
        CancellationToken cancellationToken
    )
    {
        var acknowledged = false;

        try
        {
            var command = Lease.CreateCommand(sql, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            acknowledged = true;
            created();
            Validate(cancellationToken);
        }
        catch (Exception failure) when (!acknowledged)
        {
            // WHY: A failed CREATE response does not prove whether native creation dispatched.
            // Without a successful ownership receipt, guessing DROP could remove an existing object.
            // Require whole-Host rollback, which also undoes this engine's transactional TEMP DDL.
            _boundary.RecordCleanup(
                new InvalidOperationException(
                    "Private database-image creation has no established native ownership receipt.",
                    failure));

            throw;
        }
    }

    private async ValueTask<bool> CleanupScalarTrueAsync(
        string sql,
        CancellationToken cleanupCancellationToken
    )
    {
        var command = Lease.CreateCleanupCommand(sql, cleanupCancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var value = await command
            .ExecuteScalarAsync(cleanupCancellationToken)
            .ConfigureAwait(false);

        Lease.ValidateWitness(cleanupCancellationToken);

        return value is not null and not DBNull && Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;
    }
}
