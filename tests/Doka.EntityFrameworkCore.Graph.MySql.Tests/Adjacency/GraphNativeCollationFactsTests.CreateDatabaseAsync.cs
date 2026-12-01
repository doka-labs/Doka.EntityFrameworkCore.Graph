namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeCollationFactsTests
{
    /// <summary>Checks column overrides and explicit table charsets against actual native metadata.</summary>
    [Theory]
    [MemberData(nameof(FacetOverrides))]
    public async Task CreateDatabaseAsync_MoreSpecificNativeCollation_PreservesQualifiedCharsetProvenance(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        GraphNativePropertyFacts? captured = null;
        string? nativeCharset = null;
        string? nativeCollation = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _servers.CreateDatabaseAsync(
                target,
                model => Configure(model, "both", false, characterGuid: true, finiteType: null, facetOverride: mode),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);

            await using var context = database.CreateContext();
            var descriptor = GraphModelMapping.Get(context.Model, typeof(SimpleFacetGraph));
            captured = descriptor.NativeFacts!.Properties.Single(fact => fact.EntityName == typeof(FacetNode).FullName
                && fact.PropertyName == nameof(FacetNode.Id));

            await context.Database.OpenConnectionAsync(cancellationToken);
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = """
            SELECT CHARACTER_SET_NAME, COLLATION_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'FacetNodes' AND COLUMN_NAME = 'Id'
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (await reader.ReadAsync(cancellationToken))
            {
                nativeCharset = reader.GetString(0);
                nativeCollation = reader.GetString(1);
            }
        });

        // Assert
        Assert.Null(failure);
        Assert.NotNull(captured);
        Assert.Equal("ascii", nativeCharset);
        Assert.Equal("ascii_bin", nativeCollation);
        Assert.Equal(nativeCollation, captured.Collation);
        Assert.Equal(
            mode is "table"
                ? nativeCharset
                : null,
            captured.CharacterSet?.Value);
    }
}
