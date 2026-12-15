namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeWorkspaceCommandTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reuses once-bound native values and facets without invoking the original converter again.</summary>
    [Theory]
    [MemberData(nameof(InputRecipes))]
    public async Task ExecuteWorkspaceAsync_InitializedInputRecipes_PreserveNativeFacetsNullAndOnceOnlyEncoding(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "InitializedInput_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new RecipeFault(name, schedule is "mutate");
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(frame, cancellationToken);
        var counter = new InputCounter();
        var original =
            context.Model.FindEntityType(typeof(NativeGraphInstance))!.FindProperty(nameof(NativeGraphInstance.Id))!
                .GetRelationalTypeMapping();

        var mapping = (RelationalTypeMapping)original.WithComposedConverter(
            new ValueConverter<long, long>(value => counter.Encode(value), value => value));

        await using var nativeBinding = frame.Lease.NativeConnection.CreateCommand();
        var encoded = Assert.IsType<MySqlParameter>(
            MySqlGraphCommand.BindNativeParameter(
                nativeBinding,
                new MySqlGraphParameter("initialized", mapping, 17L, true)));

        var missing = Assert.IsType<MySqlParameter>(
            MySqlGraphCommand.BindNativeParameter(
                nativeBinding,
                new MySqlGraphParameter("initializedNull", mapping, null, true)));

        var initialized = schedule is "null"
            ? missing
            : encoded;

        initialized.Size = 29;
        initialized.Precision = 11;
        initialized.Scale = 3;
        initialized.IsNullable = true;
        var recipe = MySqlGraphNativeParameter
            .CaptureNative(initialized)
            .RetainInputValue();

        var parameter = new MySqlGraphParameter("value", mapping, recipe, true);
        Assert.Equal(1, counter.Calls);
        await MySqlGraphCommand.ExecuteWorkspaceAsync(
            frame,
            $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` BIGINT NULL) ENGINE=InnoDB""",
            null,
            null,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteWorkspaceAsync(
            frame,
            $$"""INSERT INTO `{{name}}` (`Value`) VALUES (@value)""",
            [parameter],
            null,
            cancellationToken));

        var rows = await CountAsync(context, name, cancellationToken);
        var matches = await ScalarAsync(
            context,
            $$"""
            SELECT COUNT(*) FROM `{{name}}` WHERE `Value` {{(schedule is "null" ? "IS NULL" : "= 117")}}
            """,
            cancellationToken);

        fault.Armed = false;
        await MySqlGraphCommand.ExecuteCleanupAsync(frame.Lease, DropSql(name), null, cancellationToken);

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, counter.Calls); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, counter.Calls);
        var observed = Assert.IsType<MySqlParameter>(fault.Observed);
        Assert.Equal(initialized.DbType, observed.DbType);
        Assert.Equal(initialized.MySqlDbType, observed.MySqlDbType);
        Assert.Equal(initialized.Size, observed.Size);
        Assert.Equal(initialized.Precision, observed.Precision);
        Assert.Equal(initialized.Scale, observed.Scale);
        Assert.Equal(initialized.IsNullable, observed.IsNullable);
        Assert.Equal(initialized.Direction, observed.Direction);
        Assert.Equal(initialized.Value, observed.Value);
        Assert.Equal("@value", observed.ParameterName);

        if (schedule is "mutate")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Equal(0L, rows);
            Assert.Equal(0L, matches);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1L, rows);
            Assert.Equal(1L, matches);

            if (schedule is "null")
            {
                Assert.IsType<DBNull>(observed.Value);
            }
        }

        Assert.True(boundary.GatesReleased);
        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Retains original ADO evidence without promoting a replacement exception into server proof.</summary>
    [Theory]
    [MemberData(nameof(FailureOrigins))]
    public async Task ExecuteWorkspaceAsync_WorkspaceFailureCallback_ExcludesHostReplacementAndExecutingErrors(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "WorkspaceFailure_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new FailureOriginFault(name, schedule);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var replacement = await ExistingTableErrorAsync(context, cancellationToken);
        fault.Replacement = replacement;

        if (schedule is "native-known")
        {
            await MaintenanceFixture.ExecuteAsync(context, CreateSql(name), cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var sql = schedule is "native-unknown"
            ? $$"""CREATE TEMPORARY TABLE `{{name}}` (`Value` BIGINT,)"""
            : CreateSql(name);

        MySqlGraphNativeCommandFailure? evidence = null;
        List<int> completed = [];
        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteWorkspaceAsync(
            session.ReadScope.Lease,
            execution,
            sql,
            null,
            completed.Add,
            original => evidence = original,
            cancellationToken));

        var sameEpoch = evidence?.BelongsTo(session.ReadScope.Lease);
        fault.Armed = false;

        if (schedule is "native-known")
        {
            await MySqlGraphCommand.ExecuteCleanupAsync(
                session.ReadScope.Lease,
                DropSql(name),
                null,
                cancellationToken);
        }

        var remaining = await CountAsync(context, name, cancellationToken);

        // WHY: The Act phase deliberately closes session before var live = await ScalarAsync(context, "SELECT 1",
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();
        var live = await ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.Same(replacement, failure);
        Assert.Equal(1050, replacement.Number);
        Assert.Empty(completed);
        Assert.Null(remaining);
        Assert.Equal(1L, live);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        AssertFailureEvidence(schedule, evidence, sameEpoch, fault, replacement);
    }

    private static void AssertFailureEvidence(
        string schedule,
        MySqlGraphNativeCommandFailure? evidence,
        bool? sameEpoch,
        FailureOriginFault fault,
        MySqlException replacement
    )
    {
        if (schedule is "host-executing")
        {
            Assert.Null(evidence);
        }
        else
        {
            Assert.True(sameEpoch);
            var original = Assert.IsType<MySqlException>(
                Assert.IsType<MySqlGraphNativeCommandFailure>(evidence)
                    .Exception);

            Assert.Same(fault.Original, original);
            Assert.NotSame(replacement, original);
            Assert.Equal(
                schedule is "native-known"
                    ? 1050
                    : 1064,
                original.Number);
        }
    }
}
