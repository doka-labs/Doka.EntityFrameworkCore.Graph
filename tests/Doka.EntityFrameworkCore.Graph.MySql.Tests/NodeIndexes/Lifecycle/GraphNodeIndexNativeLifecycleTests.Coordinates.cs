namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    private const string TextValue = "Gr\u00FCn";

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves native UTF8 charset and collation through the shared coordinate and workspace seam.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RequireReadViewAsync_NativeText_CoordinatePreservesCharsetAndCollation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTextCoordinate,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var index = Assert.Single(binding.Descriptor.NodeIndexes);
        var contribution = Assert.Single(index.Sources);
        var component = contribution.SortKey!.Components[0];
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Path == contribution.SourcePath);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var platform = MySqlGraphNodeIndexReadPlatform.Instance;
        await using var session = await platform.OpenSessionAsync(binding, execution, cancellationToken);
        var name = "index_domain_"
            + Guid
                .NewGuid()
                .ToString("N");

        var sql = context.GetService<ISqlGenerationHelper>();
        var address = sql.DelimitIdentifier(name);
        var created = false;
        string? actual = null;
        Exception? failure = null;

        // Act
        await session.RequireReadViewAsync([source.Metadata], cancellationToken);
        var physical = await ((GraphRelationalCoordinateReadSession)session).CapturePhysicalCoordinateAsync(
            binding.Descriptor,
            component.Property!.Metadata,
            cancellationToken);

        var facts = physical.Value;
        var column = $"""{facts.ColumnType}{platform.WorkspaceDialect.CollationSql(facts, sql)}""";

        try
        {
            // WHY: The generated identifier is provider-delimited and column facts are qualified metadata;
            // the Unicode payload remains a command parameter rather than executable SQL.
            await context.Database.ExecuteSqlRawAsync(
                platform.WorkspaceDialect.CreateTemporaryTableSql(address, $$"""`Value` {{column}}"""),
                cancellationToken);

            created = true;
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = transaction.GetDbTransaction();
            command.CommandTimeout = TestExecutionPolicy.CommandTimeoutSeconds;
            command.CommandText = $$"""INSERT INTO {{address}} (`Value`) VALUES (@payload)""";
            command.Parameters.Add(
                component.Property!
                    .Metadata
                    .GetRelationalTypeMapping()
                    .CreateParameter(command, "payload", TextValue));

            await command.ExecuteNonQueryAsync(cancellationToken);
            command.Parameters.Clear();
            command.CommandText = $$"""SELECT `Value` FROM {{address}}""";
            actual = (string?)await command.ExecuteScalarAsync(cancellationToken);
            session.Validate(execution, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        if (created)
        {
            try
            {
                // WHY: A native temporary table survives rollback; owned cleanup must ignore forward cancellation.
                await context.Database.ExecuteSqlRawAsync(
                    platform.WorkspaceDialect.DropTemporaryTableSql(address),
                    CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);

        // Assert
        Assert.Equal("utf8mb4", facts.CharacterSet?.Value);
        Assert.Equal("utf8mb4_unicode_ci", facts.Collation);
        Assert.Equal(TextValue, actual);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void ConfigureTextCoordinate(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasCharSet("utf8mb4");
        model
            .Entity<NativeNode>()
            .Property(row => row.Payload)
            .HasColumnType("varchar(64)")
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node => node.HasOrderedIndex<string?>(
            "text",
            index => index
                .UseStorage(GraphNodeIndexStorage.Process)
                .WithVisibility(GraphNodeIndexVisibility.Fixed)
                .Key(row => row.Payload)
                .Nulls(GraphNodeIndexNullOrder.Last))));
    }
}
