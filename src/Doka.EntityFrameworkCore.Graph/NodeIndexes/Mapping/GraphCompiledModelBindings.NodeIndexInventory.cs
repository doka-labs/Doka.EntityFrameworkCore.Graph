namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    /// <summary>Rejects dropped, added, or renamed index records against the generated actual-type inventory.</summary>
    private static void ValidateNodeIndexInventory(
        IModel model,
        JsonElement definitions
    )
    {
        var accessCount = model.FindAnnotation(AccessTypesAnnotationName)
                ?.Value as int?
            ?? throw Invalid("Node-index inventory requires the actual known-access inventory.");

        var consumed = new HashSet<string>(StringComparer.Ordinal);

        for (var accessOrdinal = 0; accessOrdinal < accessCount; accessOrdinal++)
        {
            var accessToken = AccessTypeToken(model, accessOrdinal)
                ?? throw Invalid("A node-index inventory has no known access type.");

            var matches = definitions
                .EnumerateArray()
                .Where(definition => ProfileReader.Text(definition[0]) == accessToken)
                .ToArray();

            if (matches.Length != 1)
            {
                throw Invalid("A node-index inventory requires one matching access definition.");
            }

            var definition = matches[0];
            var inventoryName = GraphNodeIndexModelAnnotations.InventoryName(accessOrdinal);
            var annotation = model.FindAnnotation(inventoryName);

            if (definition.GetArrayLength() == 18
                || (definition.GetArrayLength() == 20 && definition[18].ValueKind is JsonValueKind.Null))
            {
                if (annotation is not null)
                {
                    throw Invalid("A generated node-index inventory lost its complete index records.");
                }

                continue;
            }

            if (annotation?.Value is not string inventory)
            {
                throw Invalid("A node-index record requires its generated actual-name inventory.");
            }

            using var document = JsonDocument.Parse(inventory);
            var names = document
                .RootElement
                .EnumerateArray()
                .Select(ProfileReader.Text)
                .ToArray();

            var records = definition[18]
                .EnumerateArray()
                .ToArray();

            if (records.Length == 0
                || !names.SequenceEqual(records.Select(record => ProfileReader.Text(record[0]))))
            {
                throw Invalid("A node-index name inventory differs from its closed manifest records.");
            }

            consumed.Add(inventoryName);

            ValidateSortKeyTypes(model, records, accessOrdinal, consumed);
        }

        if (model
            .GetAnnotations()
            .Any(annotation =>
                (annotation.Name.StartsWith(GraphNodeIndexModelAnnotations.InventoryPrefix, StringComparison.Ordinal)
                    || annotation.Name.StartsWith(GraphNodeIndexModelAnnotations.TypePrefix, StringComparison.Ordinal))
                && !consumed.Contains(annotation.Name)))
        {
            throw Invalid("The generated node-index inventory contains an extra or noncanonical entry.");
        }
    }

    private static void ValidateSortKeyTypes(
        IModel model,
        JsonElement[] records,
        int accessOrdinal,
        HashSet<string> consumed
    )
    {
        // WHY: A manifest key-type token is authorized only by its matching generated key-type annotation.
        for (var indexOrdinal = 0; indexOrdinal < records.Length; indexOrdinal++)
        {
            var typeName = GraphNodeIndexModelAnnotations.TypeName(accessOrdinal, indexOrdinal);
            var actual = model.FindAnnotation(typeName);
            var token = records[indexOrdinal][5];

            if (token.ValueKind is JsonValueKind.Null)
            {
                if (actual is not null)
                {
                    throw Invalid("A k-d index cannot carry an ordered sort-key type annotation.");
                }

                continue;
            }

            if (actual?.Value switch
                {
                    string keyToken => keyToken,
                    Type keyType => TypeToken(keyType),
                    _ => null,
                }
                != ProfileReader.Text(token))
            {
                throw Invalid("An ordered sort-key token lacks its actual generated type authority.");
            }

            consumed.Add(typeName);
        }
    }
}
