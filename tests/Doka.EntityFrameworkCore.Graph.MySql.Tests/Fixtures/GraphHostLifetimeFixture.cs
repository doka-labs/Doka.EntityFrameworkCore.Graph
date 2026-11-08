namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Allocates real nonreusing Host stamps through each selected engine's native producer.</summary>
internal static class GraphHostLifetimeFixture
{
    /// <summary>Creates one test-owned producer before the Host transaction whose stamps it will advance.</summary>
    internal static async Task<bool> CreateAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    )
    {
        var opened = context.Database.GetDbConnection()
            .State is not ConnectionState.Open;

        if (opened)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            var maria = MySqlTestSessionFacts.IsMariaDb(context);
            var table = Quote(name);

            if (maria)
            {
                await ExecuteDdlAsync(
                    context,
                    $$"""CREATE SEQUENCE {{table}} START WITH 1001 NOCYCLE""",
                    cancellationToken);
            }
            else
            {
                // WHY: MySQL has no SEQUENCE. InnoDB never reuses allocated AUTO_INCREMENT values
                // after transaction rollback, preserving the same fixture lifetime contract.
                // https://dev.mysql.com/doc/refman/8.4/en/innodb-auto-increment-handling.html
                await ExecuteDdlAsync(
                    context,
                    $$"""
                    CREATE TABLE {{table}} (`Value` BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY)
                    ENGINE=InnoDB AUTO_INCREMENT=1001
                    """,
                    cancellationToken);

                await ExecuteDdlAsync(
                    context,
                    $$"""
                    CREATE PROCEDURE {{Quote($$"""{{name}}_Next""")}} (OUT allocated BIGINT)
                    MODIFIES SQL DATA BEGIN INSERT INTO {{table}} ()
                    VALUES (); SET allocated = LAST_INSERT_ID(); END
                    """,
                    cancellationToken);
            }

            return maria;
        }
        finally
        {
            if (opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    /// <summary>Executes closed fixture identifier DDL through the actual native connection.</summary>
    internal static async Task ExecuteDdlAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var opened = context.Database.GetDbConnection()
            .State is not ConnectionState.Open;

        if (opened)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            // WHY: Identifier DDL is generated from fixture-owned names, not value interpolation.
            // Native commands preserve that distinction without bypassing EF's raw-value analyzer.
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            if (opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    /// <summary>Reads only the value allocated by this exact session's successful native producer.</summary>
    internal static async Task<long> NextAsync(
        DbContext context,
        string name,
        CancellationToken cancellationToken
    )
    {
        var opened = context.Database.GetDbConnection()
            .State is not ConnectionState.Open;

        if (opened)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            if (MySqlTestSessionFacts.IsMariaDb(context))
            {
                command.CommandText = $$"""SELECT NEXT VALUE FOR {{Quote(name)}}""";
            }
            else
            {
                command.CommandText = $$"""INSERT INTO {{Quote(name)}} () VALUES ()""";
                await command.ExecuteNonQueryAsync(cancellationToken);
                command.CommandText = "SELECT LAST_INSERT_ID()";
            }

            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }
        finally
        {
            if (opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    /// <summary>Advances an opaque Host revision inside the real native trigger that owns its change.</summary>
    internal static string AdvanceOwnerSql(
        bool maria,
        string producer,
        string owner,
        string coordinate
    )
    {
        var update = $$"""UPDATE {{Quote(owner)}} SET `Revision` = CONCAT('state-', """;
        var predicate = $$""") WHERE `Id` = {{coordinate}}""";

        return maria
            ? $$"""{{update}}NEXT VALUE FOR {{Quote(producer)}}{{predicate}}"""
            : $$"""
            BEGIN DECLARE graph_lifetime BIGINT; CALL
            {{Quote($$"""{{producer}}_Next""")}}(graph_lifetime);
            {{update}}graph_lifetime{{predicate}}; END
            """;
    }

    private static string Quote(
        string name
    ) => $$"""`{{name.Replace("`", "``", StringComparison.Ordinal)}}`""";
}
