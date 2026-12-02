namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetConventionTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SingleAsync_HostConverters_RoundTripWhilePrivateOperationalPropertiesKeepNativeTypes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await SeedAsync(context, cancellationToken);

        // Act
        var stored = await context
            .Set<ConventionNode>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 12, cancellationToken);

        var descriptor = GraphModelMapping.Get(context.Model, typeof(ConventionGraph));
        var host = context.Model.FindEntityType(typeof(ConventionNode))!;
        var node = context.Model.FindEntityType(descriptor.Workset.NodeEntityName)!;
        var header = context.Model.FindEntityType(descriptor.Workset.HeaderEntityName)!;

        // Assert
        Assert.Equal(7, stored.GraphId);
        Assert.Equal(12, stored.Id);
        Assert.True(stored.Enabled);
        Assert.Equal(s_hostToken, stored.HostToken);
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.GraphId))!));
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.Id))!));
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.Enabled))!));
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.HostToken))!));
        Assert.Equal(typeof(string), ProviderType(node.FindProperty("G0")!));
        Assert.Equal(typeof(string), ProviderType(node.FindProperty("K0")!));
        Assert.Equal(
            "7",
            node.FindProperty("G0")!.GetTypeMapping()
                .Converter!.ConvertToProvider(7L));

        Assert.Equal(
            "12",
            node.FindProperty("K0")!.GetTypeMapping()
                .Converter!.ConvertToProvider(12L));

        Assert.Equal(typeof(long), ProviderType(node.FindProperty("Sequence")!));
        Assert.Equal(typeof(Guid), ProviderType(node.FindProperty("OperationId")!));
        Assert.All(header.GetProperties(), property => Assert.Equal(typeof(bool), ProviderType(property)));
    }
}
