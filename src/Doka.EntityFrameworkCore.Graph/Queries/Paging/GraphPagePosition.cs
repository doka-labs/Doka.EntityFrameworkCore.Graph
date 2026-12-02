namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns a live-query boundary with versioned, semantically bound scalar order values.</summary>
/// <remarks>Exported data is not signed and does not preserve a historical database snapshot.</remarks>
[PublicAPI]
public sealed class GraphPagePosition
{
    // WHY: The format bounds decoder allocation independently of optional query execution budgets.
    internal const int MaximumEncodedBytes = 1_048_576;
    internal const int MaximumComponents = 256;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal GraphPagePosition(
        string binding,
        IEnumerable<object?> values
    )
    {
        Binding = binding;
        Values = values
            .Take(MaximumComponents + 1)
            .Select(GraphScalarValueCodec.Clone)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        if (Values.Length > MaximumComponents)
        {
            throw new FormatException("The position has too many order components.");
        }
    }

    internal string Binding { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal object?[] Values { get; }

    /// <summary>Exports independent UTF-8 JSON bytes in graph-position format version 1.</summary>
    /// <returns>New owned bytes containing binding and tagged scalar values.</returns>
    /// <exception cref="FormatException">The encoded position exceeds the format's one MiB limit.</exception>
    public byte[] Export()
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue("doka-graph-position");
            writer.WriteNumberValue(1);
            writer.WriteStringValue(Binding);
            writer.WriteStartArray();

            foreach (var value in Values)
            {
                GraphScalarValueCodec.Write(writer, value);
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        }

        if (buffer.WrittenCount > MaximumEncodedBytes)
        {
            throw new FormatException("The position exceeds the format's one MiB limit.");
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return buffer.WrittenSpan.ToArray();
    }

    internal void Validate(
        string expectedBinding,
        IReadOnlyList<Type> types
    )
    {
        if (Binding != expectedBinding
            || Values.Length != types.Count)
        {
            throw new FormatException("The position does not match the declared query and order shape.");
        }

        for (var index = 0; index < Values.Length; index++)
        {
            _ = GraphScalarValueCodec.RequireType(Values[index], types[index]);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static GraphPagePosition Import(
        ReadOnlyMemory<byte> bytes,
        string expectedBinding,
        IReadOnlyList<Type> types
    )
    {
        if (bytes.Length > MaximumEncodedBytes
            || types.Count > MaximumComponents)
        {
            throw new FormatException("The position exceeds the format's size or component limit.");
        }

        try
        {
            using var document = JsonDocument.Parse(
                bytes,
                new JsonDocumentOptions { MaxDepth = 8 });

            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Array
                || root.GetArrayLength() != 4
                || root[0]
                    .GetString()
                != "doka-graph-position"
                || root[1]
                    .GetInt32()
                != 1
                || root[2]
                    .GetString()
                != expectedBinding)
            {
                throw new FormatException("The position format, version or query binding does not match.");
            }

            var values = root[3];

            if (values.ValueKind != JsonValueKind.Array
                || values.GetArrayLength() > MaximumComponents
                || values.GetArrayLength() != types.Count)
            {
                throw new FormatException("The position does not have the declared order components.");
            }

            var result = new object?[values.GetArrayLength()];

            for (var index = 0; index < result.Length; index++)
            {
                result[index] = GraphScalarValueCodec.Read(values[index], types[index]);
            }

            return new GraphPagePosition(
                root[2]
                    .GetString()!,
                result);
        }
        catch (Exception exception) when (exception is JsonException
            or InvalidOperationException
            or OverflowException)
        {
            throw new FormatException("The graph position is malformed.", exception);
        }
    }
}
