namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    /// <summary>Retains native CI predicates, every PK component and independent mutable seek snapshots.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_CompositeNativePages_KeepConvertedValuesAndIndependentSeekSnapshots(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var scope = Property(metadata, nameof(PhysicalRow.Scope));
        var token = Property(metadata, nameof(PhysicalRow.Token));
        var id = Property(metadata, nameof(PhysicalRow.Id));
        var code = Property(metadata, nameof(PhysicalRow.Code));
        var kind = Property(metadata, nameof(PhysicalRow.Kind));
        var prefix = new Dictionary<IProperty, object?> { [scope] = "ALPHA" };
        using var observation = database.Probe.Observe();
        List<NativeCode> actual = [];
        List<(bool Kind, bool Code)> comparisons = [];

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken))
        using (var cursor = range.OpenCursor(
            [code, kind],
            [
                new MySqlGraphNativeProtectionRead.Comparison(kind, kind, "d"),
                new MySqlGraphNativeProtectionRead.Comparison(code, code, new NativeCode("ONE")),
            ]))
        {
            prefix[scope] = "other";

            while (await cursor.ReadAsync(1, cancellationToken) is { } page)
            {
                using (page)
                {
                    actual.Add(Assert.IsType<NativeCode>(page.Value(0, code)));
                    comparisons.Add((page.Comparison(0, 0), page.Comparison(0, 1)));
                    Assert.IsType<Guid>(page.Value(0, id));

                    // WHY: The next query must retain the actual last PK, not this mutable page value.
                    Array.Fill(Assert.IsType<byte[]>(page.Value(0, token)), (byte)255);
                    var interleaved = await ScalarAsync(context, "SELECT 1", cancellationToken);
                    Assert.Equal(1L, interleaved);
                }
            }

            Assert.Null(await cursor.ReadAsync(1, cancellationToken));
        }

        var commands = database.Probe.Commands;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { new NativeCode("one"), new NativeCode("two"), new NativeCode("three") }, actual);
        Assert.Equal(new[] { (true, true), (false, false), (true, false) }, comparisons);
        var physical = commands
            .Where(command => IsPhysical(command.Sql))
            .ToArray();

        Assert.DoesNotContain("LIMIT", physical[0].Sql, StringComparison.Ordinal);
        Assert.All(
            physical.Skip(1),
            command => Assert.Contains("LIMIT 1 FOR UPDATE", command.Sql, StringComparison.Ordinal));

        Assert.Contains(
            physical.Skip(2),
            command => command.Parameters.Count(parameter
                    => parameter.Name.StartsWith("@after", StringComparison.Ordinal))
                == 4);

        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Combines disjoint protected prefixes without accepting another requested prefix by mutation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_AlternativeRanges_PageEachActualRowOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var scope = Property(metadata, nameof(PhysicalRow.Scope));
        var code = Property(metadata, nameof(PhysicalRow.Code));
        var alternative = new Dictionary<IProperty, object?> { [scope] = "OTHER" };
        List<NativeCode> actual = [];

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [scope] = "alpha" },
            cancellationToken,
            alternative))
        using (var cursor = range.OpenCursor([code]))
        {
            alternative.Clear();

            while (await cursor.ReadAsync(2, cancellationToken) is { } page)
            {
                using (page)
                {
                    for (var index = 0; index < page.Count; index++)
                    {
                        actual.Add(Assert.IsType<NativeCode>(page.Value(index, code)));
                    }
                }
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                new NativeCode("one"), new NativeCode("two"), new NativeCode("three"), new NativeCode("outside"),
            },
            actual);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Keeps requested mutable native prefix values separate from caller and page buffers.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_CompletePrefixSnapshots_DoNotShareCallerOrPageByteArrays(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var token = Property(metadata, nameof(PhysicalRow.Token));
        var code = Property(metadata, nameof(PhysicalRow.Code));
        byte[] caller = [1];
        var prefix = new Dictionary<IProperty, object?>
        {
            [Property(metadata, nameof(PhysicalRow.Scope))] = "ALPHA",
            [Property(metadata, nameof(PhysicalRow.Ordinal))] = 1,
            [token] = caller,
            [Property(metadata, nameof(PhysicalRow.Id))] = new Guid(1, 0, 0, new byte[8]),
        };

        NativeCode? first;
        NativeCode? replay;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken))
        {
            caller[0] = 255;

            using (var cursor = range.OpenCursor([code]))
            using (var page = await cursor.ReadAsync(1, cancellationToken))
            {
                first = page is null
                    ? null
                    : (NativeCode)page.Value(0, code)!;

                if (page is not null)
                {
                    ((byte[])page.Value(0, token)!)[0] = 254;
                }
            }

            using (var cursor = range.OpenCursor([code]))
            using (var page = await cursor.ReadAsync(1, cancellationToken))
            {
                replay = page is null
                    ? null
                    : (NativeCode)page.Value(0, code)!;
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new NativeCode("one"), first);
        Assert.Equal(first, replay);
        Assert.Equal(255, caller[0]);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Drains the whole physical range while selecting only the leaf's intrinsic native type.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_SelectedTphLeafPages_DoNotMaterializeSiblingNullableColumns(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureLeaves,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(
                new SelectedLeaf
                {
                    Scope = "alpha",
                    Ordinal = 1,
                    Required = "actual leaf",
                },
                new OtherLeaf
                {
                    Scope = "alpha",
                    Ordinal = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(SelectedLeaf))
            ?? throw new InvalidOperationException("The selected actual TPH leaf is absent.");

        var required = Property(metadata, nameof(SelectedLeaf.Required));
        using var observation = database.Probe.Observe();
        string? actual;
        bool ended;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(LeafRow.Scope))] = "ALPHA" },
            cancellationToken))
        using (var cursor = range.OpenCursor([required]))
        {
            using (var page = await cursor.ReadAsync(1, cancellationToken))
            {
                actual = page is null
                    ? null
                    : (string)page.Value(0, required)!;
            }

            using var last = await cursor.ReadAsync(1, cancellationToken);
            ended = last is null;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal("actual leaf", actual);
        Assert.True(ended);
        AssertLeafPageCommands(database.Probe.Commands);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void AssertLeafPageCommands(
        IReadOnlyList<NativeCommandObservation> commands
    )
    {
        var physical = commands
            .Where(command => command.Sql.Contains("FROM `PhysicalLeaves`", StringComparison.Ordinal))
            .ToArray();

        Assert.DoesNotContain("`Kind`", physical[0].Sql, StringComparison.Ordinal);
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(2, maximumReads.Length);
        Assert.Equal(2, payloadReads.Length);
        Assert.All(
            maximumReads,
            command =>
            {
                Assert.DoesNotContain("`p`.`Kind`", command.Sql, StringComparison.Ordinal);
                Assert.DoesNotContain("`p`.`Required`", command.Sql, StringComparison.Ordinal);
                Assert.Contains("__doka_advance", command.Sql, StringComparison.Ordinal);
            });

        Assert.All(
            payloadReads,
            command =>
            {
                Assert.Contains("`p`.`Kind`", command.Sql, StringComparison.Ordinal);
                Assert.Contains("`p`.`Required`", command.Sql, StringComparison.Ordinal);
                Assert.Contains(command.Parameters, parameter => parameter.Value is "S");
            });
    }
}
