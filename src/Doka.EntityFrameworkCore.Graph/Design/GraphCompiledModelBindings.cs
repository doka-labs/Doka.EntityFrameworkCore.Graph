namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconstructs the closed declarative profile against a caller-known access and actual EF model.</summary>
internal static partial class GraphCompiledModelBindings
{
    internal const string AccessTypesAnnotationName = "Doka:Graph:KnownAccessTypes";
    internal const string HostReadProofInventoryAnnotationName = "Doka:Graph:HostReadProofInventory";

    /// <summary>Pairs selected coverage names with the existing actual known-access ordinal.</summary>
    internal static string HostReadProofInventoryItemName(
        int index
    ) => HostReadProofInventoryAnnotationName
        + ":"
        + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Names one canonical ordinal in the closed generated known-access inventory.</summary>
    internal static string AccessTypeAnnotationName(
        int index
    ) => AccessTypesAnnotationName + ":" + index.ToString(CultureInfo.InvariantCulture);

    internal static GraphModelDescriptor Read(
        IModel model,
        Type accessType
    ) => model.FindAnnotation(GraphManifest.AnnotationName)
        ?.Value is not string manifest
        ? throw new GraphMappingException(
            GraphMappingFailureReason.MissingMapping,
            $"Access '{accessType}' has no finalized graph mapping in this actual EF model.")
        : ReadManifest(
            manifest,
            definitions =>
            {
                ValidateCoverageInventory(model, definitions);
                ValidateNodeIndexInventory(model, definitions);

                // WHY: Read JSON definitions in document order while preserving validation and the first matching
                // access type.
                // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
                foreach (var definition in definitions.EnumerateArray())
                {
                    if (StringComparer.Ordinal.Equals(
                        definition[0]
                            .GetString(),
                        TypeToken(accessType)))
                    {
                        return definition[14].ValueKind is not JsonValueKind.Null
                            ? throw new GraphMappingException(
                                GraphMappingFailureReason.CompiledProfileUnsupported,
                                definition[14]
                                    .GetString()
                                ?? "This graph requires ordinary model bindings.")
                            : new ProfileReader(model, accessType).Definition(definition);
                    }
                }

                throw new GraphMappingException(
                    GraphMappingFailureReason.MissingMapping,
                    $"The graph manifest does not declare caller-known access '{accessType}'.");
            });

    private static TResult ReadManifest<TResult>(
        string manifest,
        Func<JsonElement, TResult> read
    )
    {
        try
        {
            using var document = JsonDocument.Parse(
                manifest,
                new JsonDocumentOptions { MaxDepth = 1024 });

            var root = document.RootElement;
            RequireArray(root, 2);
            var version = root[0]
                .GetInt32();

            if (version != GraphManifest.Version)
            {
                throw Invalid("The graph manifest version is unknown.");
            }

            if (root[1].ValueKind is not JsonValueKind.Array)
            {
                throw Invalid("The graph manifest definitions require an array.");
            }

            // WHY: Keep JsonElement.ArrayEnumerator unboxed while validating the closed manifest records.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var definition in root[1]
                .EnumerateArray())
            {
                if (definition.ValueKind is not JsonValueKind.Array
                    || definition.GetArrayLength() is not (18 or 19 or 20)
                    || (definition.GetArrayLength() == 20 && definition[19].ValueKind is not JsonValueKind.True))
                {
                    throw Invalid("The graph definition has an invalid field count for its closed record.");
                }
            }

            return read(root[1]);
        }
        catch (Exception exception) when (exception is JsonException
            or FormatException
            or OverflowException
            or KeyNotFoundException
            or IndexOutOfRangeException
            or ArgumentException
            or InvalidOperationException and not GraphMappingException)
        {
            throw Invalid("The graph manifest does not satisfy its closed primitive grammar: " + exception.Message);
        }
    }

    private static string Encode(
        string value
    ) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string Decode(
        string value
    ) => Encoding.UTF8.GetString(Convert.FromBase64String(value));

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);

    private static void RequireArray(
        JsonElement element,
        int count
    )
    {
        if (element.ValueKind is not JsonValueKind.Array
            || element.GetArrayLength() != count)
        {
            throw Invalid("A graph manifest record has an invalid field count.");
        }
    }
}
