namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostReadProofQualificationTests
{
    /// <summary>Compares the captured dependency tuple against the real default Unicode table representation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenConnectionAsync_DependencyDomain_RetainsActualNativeKeyCharsetCollationAndConverter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var definition = Assert.Single(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .Definitions);

        var dependency = Assert.Single(
            Assert.Single(definition.HostReadProofs)
                .Dependencies);

        var property = Assert.Single(dependency.DomainKey.Properties);
        var fact = Assert.Single(
            definition.NativeFacts!.Properties,
            item =>
                item.EntityName == dependency.Metadata.Name && item.PropertyName == nameof(NativeRule.ScopeId));

        var connection = context.Database.GetDbConnection();

        // Act
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        SELECT CHARACTER_SET_NAME, COLLATION_NAME, COLUMN_TYPE, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'HostReadRules' AND COLUMN_NAME = 'ScopeId'
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var found = await reader.ReadAsync(cancellationToken);
        var charset = found
            ? reader.GetString(0)
            : null;

        var collation = found
            ? reader.GetString(1)
            : null;

        var storeType = found
            ? reader.GetString(2)
            : null;

        var nullable = found
            ? reader.GetString(3)
            : null;

        // Assert
        Assert.True(found);
        Assert.Equal("utf8mb4", charset);
        Assert.Equal("utf8mb4_unicode_ci", collation);
        Assert.Equal(fact.Collation, collation);
        Assert.Equal(fact.ColumnType, storeType, ignoreCase: true);
        Assert.Equal("NO", nullable);

        // WHY: An explicit column collation does not prove the inherited model charset.
        // The actual native metadata above independently confirms the installed UTF8 representation.
        Assert.Null(fact.CharacterSet);
        Assert.Equal(typeof(string), fact.ProviderClrType);
        Assert.Equal(
            typeof(string),
            property.Metadata.GetTypeMapping()
                .Converter!.ProviderClrType);

        Assert.Equal(
            "domain-7",
            property.Metadata.GetTypeMapping()
                .Converter!
                .ConvertToProvider(new NativeDomain("domain-7")));

        Assert.Equal(
            nameof(NativeRule.Id),
            Assert.Single(dependency.PhysicalLocator)
                .Name);

        Assert.Contains(
            definition.NativeFacts.Indexes,
            index => index.EntityName == dependency.Metadata.Name
                && index.IsPrincipalKey
                && index.Properties.SequenceEqual(new[] { nameof(NativeRule.Id) }));

        Assert.Single(
            GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Find(dependency.Metadata)!.DomainBindings);
    }
}
