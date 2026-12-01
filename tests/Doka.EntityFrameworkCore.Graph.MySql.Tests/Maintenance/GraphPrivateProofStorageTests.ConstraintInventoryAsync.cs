namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    private static async Task<string[]> ConstraintInventoryAsync(
        NativeContext context,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT CONSTRAINT_NAME,CONSTRAINT_TYPE
        FROM information_schema.TABLE_CONSTRAINTS
        WHERE TABLE_SCHEMA=COALESCE(@schema,DATABASE()) AND TABLE_NAME=@table
        ORDER BY CONSTRAINT_NAME,CONSTRAINT_TYPE
        """;

        var schema = command.CreateParameter();
        schema.ParameterName = "@schema";
        schema.Value = (object?)metadata.GetSchema() ?? DBNull.Value;
        command.Parameters.Add(schema);
        var table = command.CreateParameter();
        table.ParameterName = "@table";
        table.Value = metadata.GetTableName();
        command.Parameters.Add(table);
        List<string> rows = [];
        await using var owner = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(owner);
        Assert.Equal(2, native.FieldCount);

        while (await native.ReadAsync(cancellationToken))
        {
            rows.Add(native.GetString(1) + ":" + native.GetString(0));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return rows.ToArray();
    }

    private static async Task<string?> ScalarTextAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private static void ConfigurePrinterProbe(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<PrinterValue>()
            .ToTable("PrinterMappings")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PrinterValue>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<PrinterValue>()
            .Property(row => row.Value)
            .HasMaxLength(64)
            .IsRequired();
    }

    /// <summary>Supplies the actual pinned native string mapping used by the literal-generator probe.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PrinterValue
    {
        /// <summary>Gets or sets the physical fixture key.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual mapped text value.</summary>
        public string Value { get; set; } = string.Empty;
    }

    /// <summary>Uses optional private proof storage without a complete Host-read proof declaration.</summary>
    public sealed class StorageGraph : GraphAccess<long, string>;

    /// <summary>Supplies complete native owner identity for private schema qualification.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StorageOwner : INativeHostEntity
    {
        /// <summary>Records forbidden Host construction during schema observation.</summary>
        public StorageOwner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the actual physical owner locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the selected native case-insensitive canonical owner key.</summary>
        public string Code { get; set; } = string.Empty;
    }
}
