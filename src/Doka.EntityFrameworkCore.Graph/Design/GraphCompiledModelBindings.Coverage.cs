namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    /// <summary>Checks selected-record presence independently of the manifest coverage slots.</summary>
    private static void ValidateCoverageInventory(
        IModel model,
        JsonElement definitions
    )
    {
        var markers = model
            .GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(
                HostReadProofInventoryAnnotationName + ":",
                StringComparison.Ordinal))
            .ToArray();

        if (model.FindAnnotation(AccessTypesAnnotationName)
                ?.Value is not int count
            || count < 0)
        {
            throw Invalid("Host-read coverage requires the actual closed known-access inventory.");
        }

        var consumed = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < count; index++)
        {
            if (model.FindAnnotation(AccessTypeAnnotationName(index))
                    ?.Value is not Type accessType)
            {
                throw Invalid("A host-read inventory ordinal has no actual caller-known access type.");
            }

            var token = TypeToken(accessType);
            var matches = definitions
                .EnumerateArray()
                .Where(definition => definition[0]
                        .GetString()
                    == token)
                .ToArray();

            if (matches.Length != 1)
            {
                throw Invalid("A host-read inventory ordinal requires one exact manifest access definition.");
            }

            var name = HostReadProofInventoryItemName(index);
            var marker = model.FindAnnotation(name);
            string[] expected = [];

            if (marker is not null)
            {
                expected = ExpectedCoverage(marker);
                consumed.Add(name);
            }

            var definition = matches[0];
            var actual = ActualCoverage(definition);

            if (!expected.SequenceEqual(actual))
            {
                throw Invalid("The generated host-read coverage differs from its actual access inventory.");
            }
        }

        if (consumed.Count != markers.Length)
        {
            throw Invalid("The host-read inventory has foreign ordinals or omitted selected coverage.");
        }
    }

    private static string[] ExpectedCoverage(
        IAnnotation marker
    )
    {
        if (marker.Value is not string text)
        {
            throw Invalid("A host-read inventory marker requires its closed scalar name list.");
        }

        using var document = JsonDocument.Parse(text);

        if (document.RootElement.ValueKind is not JsonValueKind.Array)
        {
            throw Invalid("A host-read inventory marker requires an array of names.");
        }

        var expected = document
            .RootElement
            .EnumerateArray()
            .Select(item => item.GetString()
                ?? throw Invalid("A host-read inventory name cannot be null."))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        if (expected.Length == 0
            || expected.Any(string.IsNullOrWhiteSpace)
            || expected
                .Distinct(StringComparer.Ordinal)
                .Count()
            != expected.Length
            || !expected.SequenceEqual(expected.Order(StringComparer.Ordinal)))
        {
            throw Invalid("A selected host-read inventory requires unique canonical nonempty names.");
        }

        return expected;
    }

    private static string[] ActualCoverage(
        JsonElement definition
    )
    {
        if (definition[16].ValueKind is JsonValueKind.Null)
        {
            return [];
        }

        var coverage = definition[16];
        RequireArray(coverage, 3);

        return coverage[1]
            .EnumerateArray()
            .Select(proof =>
            {
                RequireArray(proof, 6);

                return proof[0]
                        .GetString()
                    ?? throw Invalid("A host-read proof name cannot be null.");
            })
            .Order(StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
