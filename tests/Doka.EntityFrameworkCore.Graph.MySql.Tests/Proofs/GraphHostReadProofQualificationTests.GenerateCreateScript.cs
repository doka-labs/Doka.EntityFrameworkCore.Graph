namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostReadProofQualificationTests
{
    /// <summary>Checks retained server producers against actual generated DDL and installed native columns.</summary>
    [Theory]
    [MemberData(nameof(CreationTargets))]
    public async Task GenerateCreateScript_RetainedCreationFacts_MatchActualNativeIdentityDefaultAndComputedColumns(
        string target,
        bool sqlDefault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureNativeCreation(model, sqlDefault),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var descriptor = GraphModelMapping.Get(context.Model, typeof(NativeCreationGraph));
        var source = descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(NativeCreationNode));
        var properties = source.CreationProperties.ToDictionary(item => item.Property.Name, StringComparer.Ordinal);
        var columns = new Dictionary<string, (string Extra, string? Default, string? Computed)>(StringComparer.Ordinal);

        // Act
        var script = context.Database.GenerateCreateScript();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT COLUMN_NAME, EXTRA, COLUMN_DEFAULT, GENERATION_EXPRESSION FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'NativeCreationNodes' ORDER BY ORDINAL_POSITION
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(
                reader.GetString(0),
                (reader.GetString(1),
                    reader.IsDBNull(2)
                        ? null
                        : reader.GetString(2), reader.IsDBNull(3)
                        ? null
                        : reader.GetString(3)));
        }

        // Assert
        Assert.Contains("AUTO_INCREMENT", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("server-text", script, StringComparison.Ordinal);
        Assert.Contains("GENERATED", script, StringComparison.OrdinalIgnoreCase);
        Assert.True(properties[nameof(NativeCreationNode.StorageId)].NativeCreation.IsServerIdentity);
        Assert.True(properties[nameof(NativeCreationNode.StorageId)].CanOmitForNativeInsert);
        Assert.Contains(
            "auto_increment",
            columns[nameof(NativeCreationNode.StorageId)].Extra,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(GraphCreationValueSource.Data, properties[nameof(NativeCreationNode.Text)].ValueSource);
        Assert.True(properties[nameof(NativeCreationNode.Text)].NativeCreation.HasServerDefault);
        Assert.False(properties[nameof(NativeCreationNode.Text)].Property.IsNullable);
        Assert.True(properties[nameof(NativeCreationNode.Text)].CanOmitForNativeInsert);
        Assert.True(properties[nameof(NativeCreationNode.Text)].CanAssignForNativeInsert);
        Assert.Contains("server-text", columns[nameof(NativeCreationNode.Text)].Default!, StringComparison.Ordinal);
        Assert.True(properties[nameof(NativeCreationNode.Computed)].NativeCreation.IsComputed);
        Assert.False(properties[nameof(NativeCreationNode.Computed)].NativeCreation.HasServerDefault);
        Assert.True(properties[nameof(NativeCreationNode.Computed)].CanOmitForNativeInsert);
        Assert.False(properties[nameof(NativeCreationNode.Computed)].CanAssignForNativeInsert);
        Assert.Contains(
            "GENERATED",
            columns[nameof(NativeCreationNode.Computed)].Extra,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal("1", columns[nameof(NativeCreationNode.Computed)].Computed);
        Assert.False(properties[nameof(NativeCreationNode.ClientId)].NativeCreation.IsServerIdentity);
        Assert.False(properties[nameof(NativeCreationNode.ClientId)].CanOmitForNativeInsert);
        Assert.DoesNotContain(
            "auto_increment",
            columns[nameof(NativeCreationNode.ClientId)].Extra,
            StringComparison.OrdinalIgnoreCase);

        Assert.Null(columns[nameof(NativeCreationNode.ClientId)].Default);
        Assert.Empty(descriptor.HostReadProofs);
        Assert.Equal(GraphManifest.StorageFormat, descriptor.StorageShape!.Format);
    }
}
