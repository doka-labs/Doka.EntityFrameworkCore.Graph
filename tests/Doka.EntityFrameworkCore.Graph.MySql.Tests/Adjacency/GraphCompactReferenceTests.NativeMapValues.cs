namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(AllocationModes))]
    public async Task NativeMapValues_NativeNullAndOmittedProductAllocation_WorkUnderNoautovalueonzero(
        string target,
        bool original,
        bool named,
        bool nativeNull
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var role = Role(original);
        var map = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var mode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var changed = IncludeNoAutoValueOnZero(mode);
        var mapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        Exception? failure = null;
        ulong id = 0;
        var productMode = "";
        var afterMode = "";
        NativeCommandObservation[] commands = [];

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, changed, false)],
                cancellationToken);

            productMode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
            using var observation = database.Probe.Observe();

            // Act
            if (nativeNull)
            {
                var values = NativeMapValues(
                    binding.Descriptor,
                    original,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row);

                // WHY: The independent native row includes the generated column with actual NULL.
                // This is not an invented product overload; the product itself always omits that column.
                values[original
                    ? "Original"
                    : "Node"] = null;

                await NativeInsertAsync(host, map, values, cancellationToken);
            }

            id = await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);

            afterMode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
            await frame.CompleteAsync(cancellationToken);

            // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts,
            // failure disposition and zero retained ownership.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.True(id > 0);
        Assert.Contains("NO_AUTO_VALUE_ON_ZERO", productMode, StringComparison.Ordinal);
        Assert.Equal(productMode, afterMode);
        Assert.Equal(mode, restored);
        Assert.Equal(
            nativeNull
                ? 0
                : 1,
            commands.Count(command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal)));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("sql_mode", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
