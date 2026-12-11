namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the shared image data contract independently of Docker availability and startup timing.</summary>
public sealed class GraphDatabaseImagesTests
{
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>Every retained engine version has one pinned service in the actual embedded compose file.</summary>
    [Fact]
    public void Resolve_RepositoryCompose_RetainsAllFourteenPinnedImages()
    {
        // Arrange
        using var stream = typeof(GraphDatabaseImages).Assembly
                .GetManifestResourceStream("Doka.Graph.DatabaseImages")
            ?? throw new InvalidOperationException("The shared image resource was not embedded in the test assembly.");

        using var reader = new StreamReader(stream);
        string[] aliases =
        [
            "mariadb1011", "mariadb114", "mariadb118", "mariadb123", "mysql84", "mysql97",
            "postgres15", "postgres16", "postgres17", "postgres18", "postgres19",
            "sqlserver2019", "sqlserver2022", "sqlserver2025",
        ];

        // Act
        var images = GraphDatabaseImages.Parse(reader);

        // Assert
        Assert.Equal(aliases.Length, images.Count);
        Assert.All(aliases, alias => Assert.Equal(images[alias], GraphDatabaseImages.Resolve(alias)));
    }

    /// <summary>Native selection keeps all six existing patch versions of the compose file.</summary>
    [Theory]
    [InlineData("mariadb1011", "10.11.20", true)]
    [InlineData("mariadb114", "11.4.14", true)]
    [InlineData("mariadb118", "11.8.10", true)]
    [InlineData("mariadb123", "12.3.4", true)]
    [InlineData("mysql84", "8.4.13", false)]
    [InlineData("mysql97", "9.7.4", false)]
    public void Resolve_NativeProfile_PreservesItsVersionAndFamily(
        string alias,
        string version,
        bool mariaDb
    )
    {
        // Arrange
        var expectedImage = GraphDatabaseImages.Resolve(alias);

        // Act
        var target = MariaDbTarget.Resolve(alias);

        // Assert
        Assert.Equal(alias, target.Alias);
        Assert.Equal(version, target.Version);
        Assert.Equal(Version.Parse(version), target.ServerVersion);
        Assert.Equal(mariaDb, target.IsMariaDb);
        Assert.Equal(expectedImage, target.Image);
    }

    /// <summary>The other services of the compose file do not silently join native target selection.</summary>
    [Theory]
    [InlineData("postgres18")]
    [InlineData("sqlserver2019")]
    public void Resolve_PortableService_RejectsNativeProfileSelection(
        string alias
    )
    {
        // Arrange
        _ = GraphDatabaseImages.Resolve(alias);

        // Act
        var failure = Record.Exception(() => MariaDbTarget.Resolve(alias));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>Both owned native server families declare the same Unicode defaults explicitly.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MySqlArguments_NativeFamily_DeclaresUnicodeServerDefaults(
        bool mariaDb
    )
    {
        // Arrange
        const string characterSet = "--character-set-server=utf8mb4";
        const string collation = "--collation-server=utf8mb4_unicode_ci";

        // Act
        var arguments = GraphContainerPolicy.MySqlArguments(mariaDb);

        // Assert
        Assert.Equal(
            characterSet,
            Assert.Single(arguments, value => value.StartsWith("--character-set-server=", StringComparison.Ordinal)));

        Assert.Equal(
            collation,
            Assert.Single(arguments, value => value.StartsWith("--collation-server=", StringComparison.Ordinal)));
    }

    /// <summary>Comments, top-level keys and nested service keys do not change the pinned images.</summary>
    [Fact]
    public void Parse_CommentsAndOtherKeys_PreservesPinnedEntries()
    {
        // Arrange
        const string image = "postgres:18.6-bookworm@sha256:" + Digest;
        using var reader = new StringReader(
            "name: graph\n# ignored\n\nservices:\n  # ignored\n  postgres18:\n    image: "
            + image
            + "\n    environment:\n      image: ignored\n\nvolumes:\n  postgres18-data:\n");

        // Act
        var images = GraphDatabaseImages.Parse(reader);

        // Assert
        Assert.Equal(
            image,
            Assert.Single(images)
                .Value);

        Assert.Equal(
            "postgres18",
            Assert.Single(images)
                .Key);
    }

    /// <summary>Duplicate service names cannot overwrite an earlier pinned engine definition.</summary>
    [Fact]
    public void Parse_RepeatedService_RejectsAmbiguousCatalog()
    {
        // Arrange
        const string service = "  mysql84:\n    image: mysql:8.4.13@sha256:" + Digest + "\n";
        using var reader = new StringReader("services:\n" + service + service);

        // Act
        // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphDatabaseImages.Parse(reader));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>Malformed, unpinned, built or empty compose files fail before a container can be constructed.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("# comments only")]
    [InlineData("services:\n")]
    [InlineData("services:\n  mysql84:\n    build: .")]
    [InlineData("services:\n  mysql84:\n    image: mysql:8.4.13@sha256:" + Digest + "\n    build: .")]
    [InlineData("services:\n  mysql84:\n    ports: []")]
    [InlineData("services:\n  mysql84:\n    image: mysql:8.4.13")]
    [InlineData("services:\n  mysql84:\n    image: mysql@sha256:" + Digest)]
    [InlineData("services:\n  mysql84:\n    image: mysql:8.4.13@sha256:deadbeef")]
    [InlineData("services:\n  mysql84:\n    image: mysql:8.4.13@sha256:" + Digest + " unexpected")]
    [InlineData(
        "services:\n  mysql84:\n    image: mysql:8.4.13@sha256:"
        + "gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    [InlineData(
        "services:\n  mysql84:\n    image: mysql:8.4.13@sha256:"
        + Digest
        + "\n    image: mysql:9.7.4@sha256:"
        + Digest)]
    [InlineData("services:\n  mysql84 unexpected\n    image: mysql:8.4.13@sha256:" + Digest)]
    public void Parse_InvalidDataOnlyContract_RejectsCatalog(
        string catalog
    )
    {
        // Arrange
        using var reader = new StringReader(catalog);

        // Act
        // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphDatabaseImages.Parse(reader));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>Callers cannot mutate the shared parser result through its concrete collection interface.</summary>
    [Fact]
    public void Parse_ValidCatalog_ReturnsReadOnlyEntries()
    {
        // Arrange
        using var reader = new StringReader("services:\n  mysql84:\n    image: mysql:8.4.13@sha256:" + Digest);
        var images = (IDictionary<string, string>)GraphDatabaseImages.Parse(reader);

        // Act
        var failure = Record.Exception(() => images.Add("mysql97", "mysql:9.7.4@sha256:" + Digest));

        // Assert
        Assert.IsType<NotSupportedException>(failure);
        Assert.Single(images);
    }
}
