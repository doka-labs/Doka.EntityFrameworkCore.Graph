namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    /// <summary>Checks each own declaration rather than demanding ENUM sources equal their VARCHAR family.</summary>
    [Theory]
    [MemberData(nameof(ActualColumnCases))]
    public async Task ReadAsync_ActualSourceAndPrivateFamilyColumns_MatchTheirOwnCompleteDeclarations(
        string target,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var firstType = FirstFamilyColumnType(change);
        var secondType = change is "valid-set-order" or "source-set-order"
            ? "set('b','a')"
            : "enum('A','ccc')";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, firstType, secondType, firstType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var ddl = ColumnDriftDdl(change);

        if (ddl is not null)
        {
            await context.Database.ExecuteSqlRawAsync(ddl, cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(RangeGraph<string>));
        var descriptor = binding.Descriptor;
        var privateOwner = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs");

        var properties = SelectedFamilyProperties(context, privateOwner);
        var expected = properties
            .Select(property => descriptor.NativeFacts!.Properties.Single(fact
                => fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name))
            .ToArray();

        var addresses = expected
            .Select(fact => new MySqlGraphNativeColumnFacts.Address(
                fact.Schema,
                fact.TableName ?? throw new InvalidOperationException("The actual source table is absent."),
                fact.ColumnName ?? throw new InvalidOperationException("The actual source column is absent.")))
            .ToArray();

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        // Act
        var actual = await MySqlGraphNativeColumnFacts.ReadAsync(scope.Lease, execution, addresses, cancellationToken);
        var matches = new bool[actual.Length];

        for (var index = 0; index < matches.Length; index++)
        {
            matches[index] = MySqlGraphNativeColumnFacts.MatchesDeclaredColumn(
                actual[index],
                properties[index],
                expected[index]);
        }

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                change is not ("source-label" or "source-case" or "source-set-order"),
                true,
                change is not ("private-width" or "private-collation"),
            },
            matches);

        Assert.Equal(
            change is "valid-set-order" or "source-set-order"
                ? "set"
                : "enum",
            actual[0].DataType);

        Assert.Equal(
            change is "valid-set-order" or "source-set-order"
                ? "set"
                : "enum",
            actual[1].DataType);

        Assert.Equal("varchar", actual[2].DataType);
        Assert.NotEqual(actual[0].ColumnType, actual[2].ColumnType);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static string FirstFamilyColumnType(
        string change
    )
    {
        return change switch
        {
            "valid-quote" => "enum(\"a\",\"bb\")",
            "valid-space" => "ENUM('a', 'bb')",
            "valid-attributes" => "enum('a','bb') COLLATE utf8mb4_unicode_ci",
            "valid-doubledquote" => "enum('O''Brien','bb')",
            "valid-trailing" => "enum('a   ','bb ')",
            "valid-set-order" or "source-set-order" => "set('a','b')",
            _ => "enum('a','bb')",
        };
    }

    private static string? ColumnDriftDdl(
        string change
    )
    {
        return change switch
        {
            "none"
                or "valid-quote"
                or "valid-space"
                or "valid-attributes"
                or "valid-doubledquote"
                or "valid-trailing"
                or "valid-set-order" => null,
            "source-label" => "ALTER TABLE `RangeA` MODIFY `Id` ENUM('a','cc') NOT NULL",
            "source-case" => "ALTER TABLE `RangeA` MODIFY `Id` ENUM('a','BB') NOT NULL",
            "source-set-order" => "ALTER TABLE `RangeA` MODIFY `Id` SET('b','a') NOT NULL",
            "private-width" => "ALTER TABLE `RangeProofs` MODIFY `GraphAddress1` VARCHAR(4) NOT NULL",
            "private-collation" => """
                ALTER TABLE `RangeProofs` MODIFY `GraphAddress1` VARCHAR(3) CHARACTER
                SET utf8mb4 COLLATE utf8mb4_bin NOT NULL
                """,
            _ => throw new ArgumentException("Unknown actual column qualification case.", nameof(change)),
        };
    }

    private static IProperty[] SelectedFamilyProperties(
        DbContext context,
        IEntityType privateOwner
    )
    {
        return
        [
            context
                .Model
                .FindEntityType(typeof(RangeA<string>))
                ?.FindProperty(nameof(RangeA<>.Id))
            ?? throw new InvalidOperationException("The actual first source identity is absent."),
            context
                .Model
                .FindEntityType(typeof(RangeB<string>))
                ?.FindProperty(nameof(RangeB<>.Id))
            ?? throw new InvalidOperationException("The actual second source identity is absent."),
            privateOwner.FindProperty("GraphAddress1")
            ?? throw new InvalidOperationException("The actual selected family address is absent."),
        ];
    }
}
