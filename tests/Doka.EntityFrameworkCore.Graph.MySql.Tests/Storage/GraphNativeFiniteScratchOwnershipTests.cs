namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Prevents native TYPELIB observation from acquiring original-row or mutation-frame authority.</summary>
public sealed class GraphNativeFiniteScratchOwnershipTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeFiniteScratchOwnershipTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Checks graph DML, appended statements and mutation-owner adoption independently.</summary>
    public static TheoryData<string, int> Cases
    {
        get
        {
            var cases = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                for (var mode = 0; mode < 3; mode++)
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>A scratch metadata owner rejects broader effects before native dispatch.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RequireMutationOwner_MetadataScratch_CannotBypassOriginalEffectGuards(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var owner = new MySqlGraphNativeMetadataReader(scope);
        var scratch = await owner.WorksetContextAsync(
            "SELECT CAST(0 AS UNSIGNED) AS `n`, 0 AS `v` LIMIT 0",
            cancellationToken);

        var address = MySqlGraphTemporaryWorkspace.RoleAddress(scratch, "finite");
        var sql = mode == 0
            ? "UPDATE `unrelated_original` SET `Id`=1"
            : $$"""INSERT INTO {{address}} (`n`,`v`) VALUES (1,1); UPDATE `unrelated_original` SET `Id`=1""";

        // Act
        var failure = Record.Exception(() =>
        {
            if (mode == 2)
            {
                // WHY: Record.Exception completes this scratch-owner check before the enclosing mutation scope is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                scratch.RequireMutationOwner(scope, binding, cancellationToken);

                return;
            }

            _ = scratch.RequireFiniteScratch(sql, null, cancellationToken);
        });

        // Assert
        if (mode == 2)
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
        }

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
