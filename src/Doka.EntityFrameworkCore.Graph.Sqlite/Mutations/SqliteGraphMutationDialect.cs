using System.Data;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Uses SQLite's single native writer and typed RETURNING output within the Host transaction.</summary>
internal sealed partial class SqliteGraphMutationDialect : GraphRelationalMutationDialect
{
    internal static readonly SqliteGraphMutationDialect Instance = new();

    private readonly ConditionalWeakTable<GraphRelationalSessionLease, object>
        _writeOwners = new();

    internal override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";
    internal override bool ProtectionSurvivesSavepointRollback => true;

    internal override async ValueTask RequireTransactionAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (lease.NativeTransaction is not SqliteTransaction transaction
            || transaction.IsolationLevel is not IsolationLevel.Serializable
            || !await IsTransactionActiveAsync(lease, cancellationToken)
                .ConfigureAwait(false))
        {
            throw Incompatible();
        }

        await using (var command = lease.CreateCommand("PRAGMA read_uncommitted", cancellationToken))
        {
            if (Convert.ToInt64(
                    await command
                        .ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture)
                != 0)
            {
                throw Incompatible();
            }
        }

        await using (var command = lease.CreateCommand("PRAGMA query_only", cancellationToken))
        {
            if (Convert.ToInt64(
                    await command
                        .ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture)
                != 0)
            {
                throw Incompatible();
            }
        }

        lease.Validate(lease.Execution, cancellationToken);
    }

    internal override async ValueTask ProtectAsync(
        GraphRelationalSessionLease lease,
        GraphSourceDescriptor source,
        object graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        if (_writeOwners.TryGetValue(lease, out _))
        {
            return;
        }

        var sql = lease.Context.GetService<ISqlGenerationHelper>();
        var table = new GraphRelationalMutationTable(source.Metadata, sql);
        var writable = table.Properties.FirstOrDefault(property => property.GetComputedColumnSql(table.Store) is null
                && property.GetBeforeSaveBehavior() is PropertySaveBehavior.Save)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "SQLite native writer acquisition requires an actual writable mapped scalar.");

        var column = table.Column(writable);

        // WHY: An UPDATE with no matches upgrades an existing deferred transaction to SQLite's
        // native writer without changing a row or firing a row trigger. It never starts or commits Host work.
        await using var command = lease.CreateCommand(
            "UPDATE "
            + table.Address
            + " SET "
            + column
            + " = "
            + column
            + " WHERE 0 = 1",
            cancellationToken);

        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        lease.Validate(lease.Execution, cancellationToken);
        _writeOwners.Add(lease, new object());
    }

    internal override string SavepointSql(
        string marker
    ) => "SAVEPOINT " + marker;

    internal override string RollbackSql(
        string marker
    ) => "ROLLBACK TO SAVEPOINT " + marker;

    internal override string ReleaseSql(
        string marker
    ) => "RELEASE SAVEPOINT " + marker;

    internal override string InsertReturningSql(
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> slots,
        IReadOnlyList<(string Column, string StoreType)> returning
    ) =>
        (columns.Count == 0
            ? "INSERT INTO " + table + " DEFAULT VALUES"
            : "INSERT INTO "
            + table
            + " ("
            + string.Join(", ", columns)
            + ") VALUES ("
            + string.Join(", ", slots)
            + ")")
        + " RETURNING "
        + string.Join(", ", returning.Select(value => value.Column));

    internal override string UpdateCountSql(
        string table,
        string assignments,
        string predicate
    ) =>
        "UPDATE " + table + " SET " + assignments + " WHERE " + predicate + " RETURNING 1";

    internal override string DeleteCountSql(
        string table,
        string predicate
    ) =>
        "DELETE FROM " + table + " WHERE " + predicate + " RETURNING 1";

    internal override ValueTask<bool> IsTransactionActiveAsync(
        GraphRelationalSessionLease lease,
        CancellationToken cancellationToken
    )
    {
        lease.ValidateWitness(cancellationToken);
        var native = (SqliteConnection)lease.NativeConnection;

        return ValueTask.FromResult(native.Handle is { } handle && raw.sqlite3_get_autocommit(handle) == 0);
    }

    private static GraphQueryException Incompatible() => new(
        GraphQueryFailureReason.IncompatibleReadView,
        "SQLite graph writes require an active writable serializable Host transaction without dirty reads.");
}
