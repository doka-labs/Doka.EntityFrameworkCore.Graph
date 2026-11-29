namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises closed role-bound version transport and owned scalar snapshots.</summary>
public sealed class GraphVersionTransportTests
{
    /// <summary>Version transport owns all proof/address byte buffers independently of caller storage.</summary>
    [Fact]
    public void Import_ExportImport_PreservesOwnedProofAndLocatorArrays()
    {
        // Arrange
        var domain = Domain();
        var source = new byte[] { 1, 2, 3 };
        var fields = new[] { new GraphVersionField("Id", source) };
        var proof = new GraphVersionProof("Owner", "Stamp", fields, source);
        var state = new GraphVersionState(
            GraphVersionRole.Edge,
            domain,
            fields,
            "Originals",
            fields,
            proof,
            proof,
            proof,
            [new GraphVersionIdentity("Originals", fields)]);

        source[0] = 99;
        var graph = new GraphReference<int>(domain, 7);
        var exported = new GraphEdgeVersion<int, int, int>(state, graph, 1).Export();

        // Act
        var imported = GraphVersionTransport.Import(exported, GraphVersionRole.Edge, domain);
        Array.Clear(exported);
        var roundtrip = new GraphEdgeVersion<int, int, int>(imported, graph, 1).Export();

        // Assert
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(imported.Graph[0].Value));
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(imported.Version.Value));
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(imported.Incarnation.Address[0].Value));
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(imported.InstanceIncarnation!.Value));
        Assert.Equal(
            new byte[] { 1, 2, 3 },
            Assert.IsType<byte[]>(
                imported
                    .LogicalIdentity[0]
                    .Values[0].Value));

        Assert.NotEmpty(roundtrip);
        Assert.NotSame(state.Version.Value, imported.Version.Value);
    }

    /// <summary>A transport from another role or qualified store never becomes an applicable proof.</summary>
    [Fact]
    public void Import_Import_RejectsCrossRoleAndCrossStoreReplay()
    {
        // Arrange
        var domain = Domain();
        var proof = new GraphVersionProof("Owner", "Stamp", [new GraphVersionField("Id", 1)], Guid.NewGuid());
        var state = new GraphVersionState(
            GraphVersionRole.Node,
            domain,
            [new GraphVersionField("Graph", 7)],
            "Nodes",
            [new GraphVersionField("Id", 1)],
            proof,
            proof);

        var bytes = new GraphNodeVersion<int, int>(state, new GraphReference<int>(domain, 7), 1).Export();

        // Act
        var wrongRole = Record.Exception(() => GraphVersionTransport.Import(bytes, GraphVersionRole.Edge, domain));
        var wrongStore = Record.Exception(() => GraphVersionTransport.Import(
            bytes,
            GraphVersionRole.Node,
            new GraphReferenceDomain("definition", new GraphStoreAddress(1, "native", "tcp", "other", 3306, "db"))));

        // Assert
        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(wrongRole)
                .Code);

        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(wrongStore)
                .Code);
    }

    /// <summary>Malformed and arbitrary CLR metadata cannot invoke runtime type deserialization.</summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("[1,\"Edge\",\"definition\",[1,\"native\",\"tcp\",\"host\",3306,\"db\"],[],\"Edges\",[],[],[]]")]
    [InlineData("{\"$type\":\"System.IO.FileInfo\",\"path\":\"/tmp/version\"}")]
    public void Import_Import_RejectsNonClosedEnvelopes(
        string json
    )
    {
        // Arrange
        var bytes = Encoding.UTF8.GetBytes(json);

        // Act
        var failure = Record.Exception(() => GraphVersionTransport.Import(bytes, GraphVersionRole.Edge, Domain()));

        // Assert
        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(failure)
                .Code);
    }

    private static GraphReferenceDomain Domain() => new(
        "definition",
        new GraphStoreAddress(1, "native", "tcp", "host", 3306, "db"));
}
