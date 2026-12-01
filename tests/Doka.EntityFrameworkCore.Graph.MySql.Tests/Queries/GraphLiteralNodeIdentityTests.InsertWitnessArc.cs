namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    [Theory]
    [MemberData(nameof(WitnessCases))]
    public async Task
        InsertWitnessArc_ActualNativeTypedWitnessConstraints_RejectInconsistentKindScopeAndPhysicalIdentity(
            string target,
            bool converted,
            string variant,
            int expectedNumber
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, true, converted),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var descriptor = GraphModelMapping.Get(context.Model, typeof(LiteralNativeGraph));
        var shape = descriptor.StorageShape!;
        var digest = Convert.FromHexString(shape.DigestHex);
        var document = Encoding.UTF8.GetBytes(shape.Document);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjScope (S0,S1,NextGeneration) VALUES ({7L},{9L},{2UL})
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjGeneration
                (S0,S1,Generation,ShapeFormat,ShapeDigest,ShapeDocument,CoverageValidated)
            VALUES ({7L},{9L},{1UL},{1},{digest},{document},{(byte)1})
            """,
            cancellationToken);

        await InsertWitnessArc(context, "valid", cancellationToken, converted);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM LiteralAdjSimpleArc WHERE S0={7L} AND S1={9L} AND Generation={1UL}
            """,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => InsertWitnessArc(context, variant, cancellationToken, converted));
        var transactionAfter = context.Database.CurrentTransaction;

        // Assert
        Assert.Equal(
            expectedNumber,
            Assert.IsType<MySqlException>(error)
                .Number);

        Assert.Same(transaction, transactionAfter);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Null(context.Model.FindEntityType(typeof(LiteralUser))!.FindProperty("Kind"));
        Assert.Null(context.Model.FindEntityType(typeof(LiteralGroup))!.FindProperty("Kind"));
        Assert.Equal(
            s_expectedStringLiteralGroupGroupsLiteralUserGroups,
            descriptor.Adjacency!.Originals.Select(original => original.PrincipalTable.Name));
    }
}
