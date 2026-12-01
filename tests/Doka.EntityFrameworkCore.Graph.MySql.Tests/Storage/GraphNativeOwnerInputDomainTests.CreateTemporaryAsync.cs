namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeOwnerInputDomainTests
{
    /// <summary>Uses actual fields, original parameters and separately observed dictionary storage.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task CreateTemporaryAsync_QualifiedDictionaryOrOriginalRoute_PreservesOnceBoundComparison(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, profile),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        await using (var seed = Assert
            .IsType<MySqlConnection>(context.Database.GetDbConnection())
            .CreateCommand())
        {
            seed.CommandText = $$"""
                INSERT INTO {{table.Address}} (`Id`,{{table.Column(property)}}) VALUES (1,@owner)
                """;

            seed.Parameters.Add(new MySqlParameter("@owner", Seed(profile)));
            await seed.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        var calls = new EncodingCalls();
        s_calls.Value = calls;
        var firstPart = profile switch
        {
            "year" => 24L,
            "integer" => long.MaxValue,
            _ => 1L,
        };

        var firstKey = new SimpleEdgeKey<long>(firstPart, 999, EdgeKind.Undirected);
        var secondKey = new SimpleEdgeKey<long>(
            profile == "year"
                ? 69
                : 2,
            999,
            EdgeKind.Undirected);

        using var first = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(firstKey),
            cancellationToken);

        MySqlGraphNativeColumnFacts.ComparisonDomain? domain = null;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                frame,
                binding,
                first,
                columns,
                workspace,
                "input",
                cancellationToken);

            Assert.Equal(1, calls.Count);
            using var second = MySqlGraphOwnerImageInput.Bind(
                frame,
                binding,
                source,
                role,
                GraphSourceKey.Of(secondKey),
                cancellationToken);

            Assert.Equal(2, calls.Count);
            var original = await CountAsync(
                context,
                $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Column(property)}}=@value""",
                first.Parameter("value"),
                cancellationToken);

            var replay = await CountAsync(
                context,
                $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Column(property)}}=@value""",
                domain.Parameter(first, "value"),
                cancellationToken);

            Assert.Equal(original, replay);
            var native = first.CreateParameter("diagnostic");
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        profile,
                        original,
                        replay,
                        route = domain.Route(first),
                        nativeType = native.MySqlDbType,
                        valueType = native.Value?.GetType()
                            .FullName,
                        native.Value,
                        native.Size,
                        native.Precision,
                        native.Scale,
                        native.IsNullable,
                    }));

            var expectedRoute = !database.Target.IsMariaDb || profile is "year" or "float" or "null" or "decimal"
                ? MySqlGraphNativeColumnFacts.ComparisonRoute.OriginalParameter
                : MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary;

            Assert.Equal(expectedRoute, domain.Route(first));
            Assert.Equal(expectedRoute, domain.Route(second));
            if (expectedRoute is MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary)
            {
                var actual = Assert.IsType<MySqlGraphTemporaryWorkspace.Table>(domain.Table);
                var sequence = binding.Descriptor.Workset.ObservedOperationalFields()
                    .Sequence;

                await MySqlGraphCommand.ExecuteWorkspaceAsync(
                    frame,
                    $$"""
                    INSERT INTO {{actual.Address}} ({{domain.SequenceColumn}},{{domain.InputColumn}})
                    VALUES (@sequence,@value)
                    """,
                    [
                        new MySqlGraphParameter("sequence", sequence.GetRelationalTypeMapping(), 1L, false),
                        domain.Parameter(first, "value"),
                    ],
                    null,
                    cancellationToken);

                Assert.Equal(0L, await CountAsync(context, "SHOW COUNT(*) WARNINGS", null, cancellationToken));
                var staged = await CountAsync(
                    context,
                    $$"""
                    SELECT COUNT(*) FROM {{actual.Address}} d
                    JOIN {{table.Address}} c ON {{table.Column(property, "c")}}=d.{{domain.InputColumn}}
                    """,
                    null,
                    cancellationToken);

                Assert.Equal(original, staged);
                var secondOriginal = await CountAsync(
                    context,
                    $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Column(property)}}=@value""",
                    second.Parameter("value"),
                    cancellationToken);

                await MySqlGraphCommand.ExecuteWorkspaceAsync(
                    frame,
                    $$"""DELETE FROM {{actual.Address}}""",
                    null,
                    null,
                    cancellationToken);

                await MySqlGraphCommand.ExecuteWorkspaceAsync(
                    frame,
                    $$"""
                    INSERT INTO {{actual.Address}} ({{domain.SequenceColumn}},{{domain.InputColumn}})
                    VALUES (@sequence,@value)
                    """,
                    [
                        new MySqlGraphParameter("sequence", sequence.GetRelationalTypeMapping(), 2L, false),
                        domain.Parameter(second, "value"),
                    ],
                    null,
                    cancellationToken);

                Assert.Equal(0L, await CountAsync(context, "SHOW COUNT(*) WARNINGS", null, cancellationToken));
                var secondStaged = await CountAsync(
                    context,
                    $$"""
                    SELECT COUNT(*) FROM {{actual.Address}} d
                    JOIN {{table.Address}} c ON {{table.Column(property, "c")}}=d.{{domain.InputColumn}}
                    """,
                    null,
                    cancellationToken);

                Assert.Equal(secondOriginal, secondStaged);
            }
            else
            {
                Assert.Null(domain.Table);
                Assert.DoesNotContain(
                    database.Probe.Commands,
                    command => command.Sql.StartsWith(
                        "CREATE ",
                        StringComparison.Ordinal));

                if (profile == "year")
                {
                    Assert.Equal(1L, original);
                }

                if (profile == "decimal")
                {
                    // WHY: MariaDB rounds this constant predicate to the stored scale; MySQL compares
                    // the original fraction. Neither engine may be changed by dictionary promotion.
                    Assert.Equal(
                        database.Target.IsMariaDb
                            ? 1L
                            : 0L,
                        original);
                }

                if (profile == "null")
                {
                    Assert.Equal(
                        DBNull.Value,
                        first.CreateParameter("nativeNull")
                            .Value);

                    Assert.Equal(0L, original);
                }
            }

            Assert.Equal(2, calls.Count);
            domain.RequireCurrent(frame, binding, source, role);
        }
        finally
        {
            await workspace.CleanupAsync(cancellationToken);
            domain?.Dispose();
            s_calls.Value = null;
        }

        // WHY: Release first, columns and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        // WHY: The columns is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Reserves the comparison plan before cloning or creating a native dictionary.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CreateTemporaryAsync_FullRetainedBudget_NeverDispatchesDictionaryCreate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "text"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var input = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(new SimpleEdgeKey<long>(1, 2, EdgeKind.Undirected)),
            cancellationToken);

        var filler = 4096L - execution.RetainedRecords!.Value;
        execution.Retain(filler);
        MySqlGraphNativeColumnFacts.ComparisonDomain? domain = null;
        Exception? failure;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                    frame,
                    binding,
                    input,
                    columns,
                    workspace,
                    "budget",
                    cancellationToken);
            });
        }
        finally
        {
            execution.Release(filler);
        }

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Release input, columns and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        input.Dispose();

        // WHY: The columns is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The full budget was ignored."),
            cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Null(domain);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "CREATE ",
                StringComparison.Ordinal));

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
