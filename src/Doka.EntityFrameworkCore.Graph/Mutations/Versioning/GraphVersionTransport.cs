namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns the closed version envelope independently of any arbitrary CLR deserializer.</summary>
internal static class GraphVersionTransport
{
    internal static byte[] Export(
        GraphVersionState state
    )
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(1);
            writer.WriteStringValue(state.Role.ToString());
            writer.WriteStringValue(state.Domain.DefinitionIdentity);
            var store = state.Domain.StoreAddress;
            writer.WriteStartArray();
            writer.WriteNumberValue(store.Format);
            writer.WriteStringValue(store.Provider);
            writer.WriteStringValue(store.Transport);
            writer.WriteStringValue(store.Endpoint);
            if (store.Port is { } port)
            {
                writer.WriteNumberValue(port);
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WriteStringValue(store.Database);
            writer.WriteEndArray();
            WriteFields(writer, state.Graph);
            writer.WriteStringValue(state.Source);
            WriteFields(writer, state.Address);
            WriteProof(writer, state.Version);
            WriteProof(writer, state.Incarnation);
            if (state.InstanceIncarnation is { } instance)
            {
                WriteProof(writer, instance);
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WriteStartArray();

            // WHY: Keep ordered index access to write logical identities in their transported order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < state.LogicalIdentity.Count; index++)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(state.LogicalIdentity[index].Source);
                WriteFields(writer, state.LogicalIdentity[index].Values);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            if (state.Kind is { } kind)
            {
                writer.WriteNumberValue((int)kind);
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WriteEndArray();
        }

        return stream.ToArray();
    }

    internal static GraphVersionState Import(
        ReadOnlyMemory<byte> json,
        GraphVersionRole role,
        GraphReferenceDomain domain
    )
    {
        try
        {
            using var document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions { MaxDepth = 12 });

            var root = document.RootElement;
            RequireLength(root, 12);

            if (root[0]
                    .GetInt32()
                != 1
                || root[1]
                    .GetString()
                != role.ToString())
            {
                throw Invalid();
            }

            var address = root[3];
            RequireLength(address, 6);
            var store = new GraphStoreAddress(
                address[0]
                    .GetInt32(),
                Text(address[1]),
                Text(address[2]),
                Text(address[3]),
                address[4].ValueKind is JsonValueKind.Null
                    ? null
                    : address[4]
                        .GetUInt32(),
                Text(address[5]));

            var actual = new GraphReferenceDomain(Text(root[2]), store);

            if (!actual.Equals(domain))
            {
                throw Invalid();
            }

            var identities = root[10];
            if (identities.ValueKind is not JsonValueKind.Array
                || identities.GetArrayLength() > 2)
            {
                throw Invalid();
            }

            var logical = new GraphVersionIdentity[identities.GetArrayLength()];
            for (var index = 0; index < logical.Length; index++)
            {
                RequireLength(identities[index], 2);
                logical[index] = new GraphVersionIdentity(Text(identities[index][0]), ReadFields(identities[index][1]));
            }

            EdgeKind? kind = root[11].ValueKind is JsonValueKind.Null
                ? null
                : (EdgeKind)root[11]
                    .GetInt32();

            if (kind is not null and not (EdgeKind.Directed or EdgeKind.Undirected))
            {
                throw Invalid();
            }

            return new GraphVersionState(
                role,
                actual,
                ReadFields(root[4]),
                Text(root[5]),
                ReadFields(root[6]),
                ReadProof(root[7]),
                ReadProof(root[8]),
                root[9].ValueKind is JsonValueKind.Null
                    ? null
                    : ReadProof(root[9]),
                logical,
                kind);
        }
        catch (Exception failure) when (failure is JsonException
            or InvalidOperationException
            or FormatException
            or OverflowException
            or ArgumentException)
        {
            throw new GraphException(
                GraphErrorCode.InvalidVersionProof,
                "The version proof is malformed or belongs to another role, definition or store.",
                failure);
        }
    }

    private static void WriteFields(
        Utf8JsonWriter writer,
        IReadOnlyList<GraphVersionField> fields
    )
    {
        writer.WriteStartArray();

        // WHY: Keep ordered index access to write transported fields in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < fields.Count; index++)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(fields[index].Property);
            GraphScalarValueCodec.Write(writer, fields[index].Value);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
    }

    private static ReadOnlyCollection<GraphVersionField> ReadFields(
        JsonElement value
    )
    {
        if (value.ValueKind is not JsonValueKind.Array)
        {
            throw Invalid();
        }

        var result = new GraphVersionField[value.GetArrayLength()];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < result.Length; index++)
        {
            RequireLength(value[index], 2);
            var name = Text(value[index][0]);
            if (!names.Add(name))
            {
                throw Invalid();
            }

            result[index] = new GraphVersionField(name, GraphScalarValueCodec.Read(value[index][1]));
        }

        return Array.AsReadOnly(result);
    }

    private static void WriteProof(
        Utf8JsonWriter writer,
        GraphVersionProof proof
    )
    {
        writer.WriteStartArray();
        writer.WriteStringValue(proof.Entity);
        writer.WriteStringValue(proof.Property);
        WriteFields(writer, proof.Address);
        GraphScalarValueCodec.Write(writer, proof.Value);
        writer.WriteEndArray();
    }

    private static GraphVersionProof ReadProof(
        JsonElement value
    )
    {
        RequireLength(value, 4);

        return new GraphVersionProof(
            Text(value[0]),
            Text(value[1]),
            ReadFields(value[2]),
            GraphScalarValueCodec.Read(value[3]));
    }

    private static string Text(
        JsonElement value
    ) => value.GetString() ?? throw Invalid();

    private static void RequireLength(
        JsonElement value,
        int length
    )
    {
        if (value.ValueKind is not JsonValueKind.Array
            || value.GetArrayLength() != length)
        {
            throw Invalid();
        }
    }

    private static ArgumentException Invalid() => new("Invalid closed version envelope.");
}
