namespace Doka.EntityFrameworkCore.Graph.Packaging.Tests;

/// <summary>Inspects real shipping artifacts without rebuilding or resolving dependencies inside ordinary
/// tests.</summary>
public sealed class PackageContractTests
{
    /// <summary>Verifies metadata, useful package content and exact dependencies at both private ABI
    /// boundaries.</summary>
    /// <param name="packageId">The shipping package being inspected.</param>
    /// <param name="dependencyId">The direct private-ABI dependency, or null for the independent core.</param>
    [Theory(Explicit = true)]
    [Trait("Lane", "Packaging")]
    [InlineData("Doka.Graph", null)]
    [InlineData("Doka.EntityFrameworkCore.Graph", "Doka.Graph")]
    [InlineData("Doka.EntityFrameworkCore.Graph.MySql", "Doka.EntityFrameworkCore.Graph")]
    [InlineData("Doka.EntityFrameworkCore.Graph.Postgres", "Doka.EntityFrameworkCore.Graph")]
    [InlineData("Doka.EntityFrameworkCore.Graph.Sqlite", "Doka.EntityFrameworkCore.Graph")]
    [InlineData("Doka.EntityFrameworkCore.Graph.SqlServer", "Doka.EntityFrameworkCore.Graph")]
    public void Attribute_ShippingPackage_PreservesMetadataDocumentationAndExactPrivateAbi(
        string packageId,
        string? dependencyId
    )
    {
        // Arrange
        var directory = Environment.GetEnvironmentVariable("DOKA_GRAPH_PACKAGE_DIRECTORY")
            ?? throw new InvalidOperationException(
                "Set DOKA_GRAPH_PACKAGE_DIRECTORY to the isolated six-package pack output.");

        var package = Assert.Single(
            Directory.EnumerateFiles(directory, "*.nupkg"),
            path => string.Equals(
                ReadMetadata(path)
                    .Elements()
                    .Single(element => element.Name.LocalName == "id")
                    .Value,
                packageId,
                StringComparison.Ordinal));

        using var archive = ZipFile.OpenRead(package);
        var metadata = ReadMetadata(archive);
        var ns = metadata.Name.Namespace;
        var version = metadata.Element(ns + "version")!.Value;
        var repository = metadata.Element(ns + "repository");
        var dependencies = metadata
            .Descendants(ns + "dependency")
            .ToArray();

        // Act
        var dependency = dependencyId is null
            ? null
            : Assert.Single(
                dependencies,
                item => item.Attribute("id")
                        ?.Value
                    == dependencyId);

        // Assert
        Assert.Equal(
            packageId,
            metadata.Element(ns + "id")
                ?.Value);

        Assert.Equal(
            "Dominic Kalkbrenner",
            metadata.Element(ns + "authors")
                ?.Value);

        Assert.Equal(
            "MIT",
            metadata.Element(ns + "license")
                ?.Value);

        Assert.Equal(
            "expression",
            metadata
                .Element(ns + "license")
                ?.Attribute("type")
                ?.Value);

        Assert.Equal(
            "README.md",
            metadata.Element(ns + "readme")
                ?.Value);

        Assert.False(
            string.IsNullOrWhiteSpace(
                metadata.Element(ns + "description")
                    ?.Value));

        Assert.Contains(
            "graph",
            metadata.Element(ns + "tags")
                ?.Value
            ?? string.Empty,
            StringComparison.Ordinal);

        Assert.Equal(
            "https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph",
            metadata.Element(ns + "projectUrl")
                ?.Value);

        Assert.Equal(
            "git",
            repository?.Attribute("type")
                ?.Value);

        Assert.Equal(
            "https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph",
            repository?.Attribute("url")
                ?.Value);

        Assert.NotNull(archive.GetEntry("README.md"));
        Assert.NotNull(archive.GetEntry("LICENSE"));
        Assert.NotNull(archive.GetEntry($"lib/net10.0/{packageId}.dll"));
        Assert.NotNull(archive.GetEntry($"lib/net10.0/{packageId}.xml"));
        Assert.DoesNotContain(
            dependencies,
            item => item.Attribute("id")
                    ?.Value
                == "Microsoft.CodeAnalysis.PublicApiAnalyzers");

        if (dependency is not null)
        {
            Assert.Equal(
                $"[{version}]",
                dependency.Attribute("version")
                    ?.Value);
        }

        Assert.False(string.IsNullOrWhiteSpace(version));
    }

    private static XElement ReadMetadata(
        string package
    )
    {
        using var archive = ZipFile.OpenRead(package);

        return ReadMetadata(archive);
    }

    private static XElement ReadMetadata(
        ZipArchive archive
    )
    {
        using var stream = Assert
            .Single(
                archive.Entries,
                entry => entry.FullName.EndsWith(
                    ".nuspec",
                    StringComparison.Ordinal))
            .Open();

        var document = XDocument.Load(stream);

        return Assert.Single(document.Root!.Elements(), element => element.Name.LocalName == "metadata");
    }
}
