namespace Doka.Graph.Testing.Containers;

/// <summary>Reads the image pins of docker/compose.yml, embedded into each nonshipping consumer.</summary>
internal static class GraphDatabaseImages
{
    private static readonly IReadOnlyDictionary<string, string> s_images = ReadCatalog();

    /// <summary>Gets the exact tag and digest of an explicitly supported service.</summary>
    internal static string Resolve(
        string alias
    ) => s_images.TryGetValue(alias, out var image)
        ? image
        : throw new InvalidOperationException("Unknown docker/compose.yml database service: " + alias);

    /// <summary>Reads the pinned image of every service of docker/compose.yml as data.</summary>
    internal static IReadOnlyDictionary<string, string> Parse(
        TextReader reader
    )
    {
        const string invalid =
            "docker/compose.yml requires uniquely named services that each pin exactly one tagged SHA-256 image.";

        ArgumentNullException.ThrowIfNull(reader);
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        var inServices = false;
        string? service = null;

        while (reader.ReadLine() is { } line)
        {
            var entry = line.Trim();

            if (entry.Length == 0
                || entry.StartsWith('#'))
            {
                continue;
            }

            if (line[0] != ' ')
            {
                RequireImage(service, images, invalid);
                service = null;
                inServices = entry == "services:";

                continue;
            }

            if (!inServices)
            {
                continue;
            }

            if (line.StartsWith("  ", StringComparison.Ordinal)
                && line[2] != ' ')
            {
                RequireImage(service, images, invalid);
                service = entry.EndsWith(':')
                    ? entry[..^1]
                    : throw new InvalidOperationException(invalid);

                if (service.Length == 0
                    || images.ContainsKey(service))
                {
                    throw new InvalidOperationException(invalid);
                }

                continue;
            }

            // WHY: Only keys of the service itself count; the same words deeper in a service are its own data.
            if (!line.StartsWith("    ", StringComparison.Ordinal)
                || line[4] == ' ')
            {
                continue;
            }

            if (entry.StartsWith("build:", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(invalid);
            }

            if (!entry.StartsWith("image:", StringComparison.Ordinal))
            {
                continue;
            }

            var image = entry["image:".Length..]
                .Trim();

            if (service is null
                || !IsPinnedImage(image)
                || !images.TryAdd(service, image))
            {
                throw new InvalidOperationException(invalid);
            }
        }

        RequireImage(service, images, invalid);

        return images.Count == 0
            ? throw new InvalidOperationException("docker/compose.yml must pin the image of at least one service.")
            : new ReadOnlyDictionary<string, string>(images);
    }

    private static void RequireImage(
        string? service,
        Dictionary<string, string> images,
        string message
    )
    {
        if (service is not null
            && !images.ContainsKey(service))
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Loads the catalog from this assembly so independently built consumers retain the same data.</summary>
    private static IReadOnlyDictionary<string, string> ReadCatalog()
    {
        using var stream = typeof(GraphDatabaseImages).Assembly
                .GetManifestResourceStream("Doka.Graph.DatabaseImages")
            ?? throw new InvalidOperationException("The embedded docker/compose.yml is missing.");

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
