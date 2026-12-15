namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves one independently selected complete address contract under a held owner scope.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="variant">The protected, wrong-scope, contradictory or ordinary binding form.</param>
    [Theory]
    [MemberData(nameof(OwnedAddressCases))]
    public async Task BindAddress_AnOwnedAddress_KeepsItsScopeAndAllOverlappingCoordinates(
        string target,
        int variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", false, false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, false);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(NodeRow));
        var address = new[] { nameof(NodeRow.Graph), nameof(NodeRow.Tenant), nameof(NodeRow.Physical) }
            .Select(name => source.Metadata.FindProperty(name)
                ?? throw new InvalidOperationException("The fixture lost its complete mapped node address."))
            .ToArray();

        var selectedAddress = variant is 2
            ? address
                .Concat([address[2]])

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : address;

        var values = OwnedAddressValues(variant);

        var effectsBefore = facts.EffectsMayHaveDispatched;
        var retainedBefore = FixtureRetained(execution);
        var guardPrefix = $$"""
            FROM `StoreNodes` {{(database.Target.IsMariaDb ? "FORCE INDEX" : "USE INDEX")}} (
            """;

        object? primed = null;

        if (variant is not 0)
        {
            // WHY: Warm the held owner with a valid address before testing reuse for a different binding.
            // A cached accepted prefix must not hide a foreign scope, contradiction, or ordinary-read guard.
            using var warm = MySqlGraphWriterSourceQuery.BindAddress(
                protection,
                source,
                address,
                [s_scope.Graph, s_scope.Tenant, s_first],
                MySqlGraphWriterLock.Share);

            using var warmRows = await warm.ReadAsync(execution, 2, cancellationToken);
            primed = warm.Value(
                FixtureSingle(
                    FixtureBatch(warmRows)
                        .Rows),
                address[2]);
        }

        using var observation = database.Probe.Observe();
        bool hasRows;
        object? actual;

        // Act
        using (var root = variant is 3
            ? MySqlGraphWriterSourceQuery.BindAddress(
                frame,
                source,
                protection.GraphKey,
                selectedAddress,
                values,
                MySqlGraphWriterLock.Share)
            : MySqlGraphWriterSourceQuery.BindAddress(
                protection,
                source,
                selectedAddress,
                values,
                MySqlGraphWriterLock.Share))
        using (var rows = await root.ReadAsync(execution, 2, cancellationToken))
        {
            hasRows = rows is not null;
            actual = rows is null
                ? null
                : root.Value(
                    FixtureSingle(
                        FixtureBatch(rows)
                            .Rows),
                    address[2]);
        }

        var commands = database.Probe.Commands;
        var effectsAfter = facts.EffectsMayHaveDispatched;
        var retainedAfter = execution.RetainedRecords;
        var openReadersAfterRead = database.Probe.OpenReaders;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        if (variant is not 0)
        {
            Assert.Equal(s_first, primed);
        }

        if (variant is 1 or 2)
        {
            Assert.False(hasRows);
        }
        else
        {
            Assert.True(hasRows);
            Assert.Equal(s_first, actual);
        }

        if (variant is 3)
        {
            Assert.Contains(commands, command => command.Sql.Contains(guardPrefix, StringComparison.Ordinal));
        }
        else
        {
            Assert.DoesNotContain(commands, command => command.Sql.Contains(guardPrefix, StringComparison.Ordinal));
        }

        Assert.Equal(effectsBefore, effectsAfter);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Equal(0, openReadersAfterRead);
    }

    private static object?[] OwnedAddressValues(
        int variant
    ) => variant switch
    {
        0 or 3 => [s_scope.Graph, s_scope.Tenant, s_first],
        1 => [s_scope.Graph + 1, s_scope.Tenant, s_first],
        2 => [s_scope.Graph, s_scope.Tenant, s_first, s_second],
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };
}
