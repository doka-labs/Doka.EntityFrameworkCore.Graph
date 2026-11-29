namespace Doka.Graph.Testing.Containers;

/// <summary>Reads the single pinned database-image catalog linked into each nonshipping consumer.</summary>
internal static class GraphDatabaseImages
{
    private static readonly IReadOnlyDictionary<string, string> s_images = ReadCatalog();

    /// <summary>Gets the exact tag and digest for an explicitly supported image stage.</summary>
    internal static string Resolve(
        string alias
    ) => s_images.TryGetValue(alias, out var image)
        ? image
        : throw new InvalidOperationException("Unknown repository database-image stage: " + alias);

    /// <summary>Validates data-only catalog rows without executing Dockerfile instructions.</summary>
    internal static IReadOnlyDictionary<string, string> Parse(
        TextReader reader
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        var images = new Dictionary<string, string>(StringComparer.Ordinal);

        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 0
                || parts[0]
                    .StartsWith('#'))
            {
                continue;
            }

            if (parts is not ["FROM", var image, "AS", var alias]
                || !IsPinnedImage(image)
                || !images.TryAdd(alias, image))
            {
                throw new InvalidOperationException(
                    "The database-image catalog requires unique named FROM entries with a tag and SHA-256 digest.");
            }
        }

        if (images.Count == 0)
        {
            throw new InvalidOperationException("The database-image catalog must not be empty.");
        }

        return new ReadOnlyDictionary<string, string>(images);
    }

    /// <summary>Loads the catalog from this assembly so independently built consumers retain the same data.</summary>
    private static IReadOnlyDictionary<string, string> ReadCatalog()
    {
        using var stream = typeof(GraphDatabaseImages).Assembly
                .GetManifestResourceStream("Doka.Graph.DatabaseImages")
            ?? throw new InvalidOperationException("The embedded repository database-image catalog is missing.");

        using var reader = new StreamReader(stream);

        return Parse(reader);
    }

    /// <summary>Requires an explicit image tag and a canonical lowercase SHA-256 pin.</summary>
    private static bool IsPinnedImage(
        string image
    )
    {
        var pin = image.IndexOf("@sha256:", StringComparison.Ordinal);

        if (pin <= 0
            || image.Length != pin + 8 + 64)
        {
            return false;
        }

        var tag = image.LastIndexOf(':', pin - 1);

        if (tag <= image.LastIndexOf('/', pin - 1)
            || tag == pin - 1)
        {
            return false;
        }

        foreach (var character in image.AsSpan(pin + 8))
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }
}
