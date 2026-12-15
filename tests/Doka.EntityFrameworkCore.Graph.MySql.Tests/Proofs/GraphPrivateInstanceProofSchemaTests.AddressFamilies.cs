namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    /// <summary>Pairs incompatible instance address domains with every selected engine.</summary>
    public static TheoryData<string, string> InvalidAddressFamilies()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "decimal");
            cases.Add(target, "text");
            cases.Add(target, "blob");
        }

        return cases;
    }

    /// <summary>Rejects lossy proof addresses at model finalization, before executing any DDL.</summary>
    [Theory]
    [MemberData(nameof(InvalidAddressFamilies))]
    public async Task Model_UnrepresentableAddressFamily_RejectsTheCompleteProofAddress(
        string target,
        string family
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        await using var context = new NativeContext(options.Options)
        {
            EngineVersion = database.Target.ServerVersion,
            Configuration = family switch
            {
                // WHY: No single DECIMAL can hold both 65 integral digits and 30 fractional digits.
                "decimal" => model => ConfigureRange<decimal>(
                    model,
                    "decimal(65,0)",
                    "decimal(65,30)",
                    "decimal(65,0)"),
                "text" => model => ConfigureRange<string>(model, "text", "text", "text"),
                "blob" => model => ConfigureRange<byte[]>(model, "blob", "blob", "blob"),
                _ => throw new ArgumentOutOfRangeException(nameof(family)),
            },
        };

        // Act
        // WHY: Record reads the model synchronously inside the context lifetime.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
        Assert.Contains(
            family is "decimal"
                ? "requires precision 95"
                : "TEXT/BLOB",
            mapping.Message,
            StringComparison.Ordinal);
    }
}
