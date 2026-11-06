namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Encodes the immutable complete storage shape once for shared native readers and writers.</summary>
internal sealed class GraphRelationalAdjacencyShape
{
    private static readonly ConditionalWeakTable<GraphStorageShape, GraphRelationalAdjacencyShape> s_encodings = new();

    private GraphRelationalAdjacencyShape(
        GraphStorageShape shape
    )
    {
        Format = shape.Format;
        Document = Encoding.UTF8.GetBytes(shape.Document);
        Digest = Convert.FromHexString(shape.DigestHex);
    }

    /// <summary>Gets the exact storage-document format.</summary>
    internal int Format { get; }

    /// <summary>Gets model-owned UTF-8 bytes; command parameters require their own snapshot.</summary>
    internal byte[] Document { get; }

    /// <summary>Gets model-owned digest bytes without replacing complete document comparison.</summary>
    internal byte[] Digest { get; }

    /// <summary>Returns model-owned buffers; command parameters must use independent snapshots.</summary>
    internal static GraphRelationalAdjacencyShape For(
        GraphStorageShape shape
    ) =>
        s_encodings.GetValue(shape, static value => new GraphRelationalAdjacencyShape(value));
}
