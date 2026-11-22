namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Uses native SQL as the independent oracle for pure graph-instance reference comparison.</summary>
public sealed class GraphReferenceNativeEqualityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphReferenceNativeEqualityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string, string> UnknownAliases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "same", "SAME");
                cases.Add(target.Alias, "Caf\u00e9", "CAFE");
                cases.Add(target.Alias, "a", "a ");
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> MissingPreferredDeclarations
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(MissingPreferredDeclarations))]
    public async Task NodeKey_AllActualDeclarations_AreNormalizedWhenThePreferredSourceHasNone(
        string target,
        bool conflict
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                conflict
                    ? "preferred-missing-conflict"
                    : "preferred-missing"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));
        var firstHash = comparison.QualifiedComparer?.GetHashCode(source.Reference.Key);
        var secondHash = comparison.QualifiedComparer?.GetHashCode(consumer.Reference.Key);

        // Assert
        Assert.True(expected);
        Assert.Null(
            consumer.Binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Instance)
                .GraphKey!.Components[0].Comparison);

        if (conflict)
        {
            Assert.Equal(GraphSupportStatus.Unsupported, comparison.Support.Status);
            Assert.Equal(
                "GraphInstanceComparisonConflict",
                Assert.Single(comparison.Support.Requirements)
                    .Code);

            Assert.IsType<GraphQueryException>(error);
            Assert.Null(comparison.QualifiedComparer);
        }
        else
        {
            Assert.Equal(GraphSupportStatus.Supported, comparison.Support.Status);
            Assert.Null(error);
            Assert.NotNull(comparison.QualifiedComparer);
            Assert.Equal(firstHash, secondHash);
        }

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Equals_TheQualifiedUnicodeProviderProfile_RejectsANativeDistinctInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "provider"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "same", "b", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("same"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("b"));

        var node = new NodeReference<TextKey, long>(source.Reference, 17);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        var comparer = Assert.IsType<IEqualityComparer<TextKey>>(comparison.QualifiedComparer, exactMatch: false);
        using var observation = database.Probe.Observe();

        // Act
        var equal = comparer.Equals(source.Reference.Key, consumer.Reference.Key);
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.False(expected);
        Assert.False(equal);
        Assert.Equal(
            "reference",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_DefaultUnicodeCiIdenticalKeys_WorkWithoutAnAliasComparerOrReferenceIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "unknown"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var key = new TextKey("same");
        var source = first
            .Graph<TextGraph>()
            .InGraph(key);

        var consumer = second
            .Graph<TextGraph>()
            .InGraph(key);

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        using var observation = database.Probe.Observe();

        // Act
        var result = consumer.NodeKey(reference);
        var copied = consumer.Reference;

        // Assert
        Assert.Equal(17, result);
        Assert.Equal(source.Reference, copied);
        Assert.Equal(GraphSupportStatus.Undetermined, comparison.Support.Status);
        Assert.Null(comparison.QualifiedComparer);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(UnknownAliases))]
    public async Task NodeKey_UnknownNonexactUnicodeAliases_AreNotReportedAsForeignInstances(
        string target,
        string left,
        string right
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "unknown"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var expected = await NativeEqualAsync(first, left, right, "utf8mb4_unicode_ci", cancellationToken);
        var source = first
            .Graph<TextGraph>()
            .InGraph(new TextKey(left));

        var consumer = second
            .Graph<TextGraph>()
            .InGraph(new TextKey(right));

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(reference));

        // Assert
        Assert.True(expected);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(UnknownAliases))]
    public async Task NodeKey_DeclaredProviderEquality_MatchesUnicodeCaseAccentAndPaddingWithEqualHashes(
        string target,
        string left,
        string right
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "provider"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var expected = await NativeEqualAsync(first, left, right, "utf8mb4_unicode_ci", cancellationToken);
        var source = first
            .Graph<TextGraph>()
            .InGraph(new TextKey(left));

        var consumer = second
            .Graph<TextGraph>()
            .InGraph(new TextKey(right));

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        var comparer = Assert.IsType<IEqualityComparer<TextKey>>(comparison.QualifiedComparer, exactMatch: false);
        using var observation = database.Probe.Observe();

        // Act
        var key = consumer.NodeKey(reference);
        var equal = comparer.Equals(source.Reference.Key, consumer.Reference.Key);
        var firstHash = comparer.GetHashCode(source.Reference.Key);
        var secondHash = comparer.GetHashCode(consumer.Reference.Key);

        // Assert
        Assert.True(expected);
        Assert.Equal(17, key);
        Assert.True(equal);
        Assert.Equal(firstHash, secondHash);
        Assert.Equal(GraphSupportStatus.Supported, comparison.Support.Status);
        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_QualifiedNoPadBinaryProfile_PreservesAGenuinelyDistinctSuffix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var noPad = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target)
            .IsMariaDb
            ? "utf8mb4_nopad_bin"
            : "utf8mb4_0900_bin";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "nopad", noPad),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "a", "a ", noPad, cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("a"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("a "));

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(reference));

        // Assert
        Assert.False(expected);
        Assert.Equal(
            "reference",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_AModelOnlyVoComparer_DoesNotBecomeAProviderStringContract(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "model"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var descriptor = consumer.Binding.Descriptor;
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.True(expected);
        Assert.IsType<GraphQueryException>(error);
        Assert.All(descriptor.Sources, mappedSource => Assert.Null(mappedSource.GraphKey!.Components[0].Comparison));
        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_FirstPrincipalProviderProvenance_IsRetainedWithoutDuplicateLocalDeclarations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "inherited"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var keys = consumer
            .Binding
            .Descriptor
            .Sources
            .Select(item => item.GraphKey!)
            .ToArray();

        using var observation = database.Probe.Observe();

        // Act
        var actual = consumer.NodeKey(node);

        // Assert
        Assert.True(expected);
        Assert.Equal(1, actual);
        Assert.All(
            keys,
            key =>
            {
                var declaration = Assert.IsType<GraphKeyComparisonDescriptor>(key.Components[0].Comparison);
                Assert.Equal(GraphKeyComparisonChannel.Provider, declaration.Channel);
                Assert.Equal(typeof(TextInstance).FullName, declaration.Declaration.EntityName);
                Assert.Equal(nameof(TextInstance.Id), declaration.Declaration.Name);
            });

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Equals_AnIndependentNativeOracle_ExposesAFalseOpaqueHostComparisonAssertion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "wrong"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var scope = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            scope.Binding.Descriptor);

        var comparer = Assert.IsType<IEqualityComparer<TextKey>>(comparison.QualifiedComparer, exactMatch: false);

        // Act
        var asserted = comparer.Equals(new TextKey("Caf\u00e9"), new TextKey("CAFE"));

        // Assert
        Assert.True(expected);
        Assert.False(asserted);

        // WHY: An opaque Host assertion is not a runtime theorem. This mismatched test profile
        // deliberately fails the independent oracle and must never be cited as native qualification.
        Assert.NotEqual(expected, asserted);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_ContradictoryDeclaredSourceComparisons_CannotSelectAConvenientFirstProfile(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "conflict"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.True(expected);
        Assert.Equal(GraphSupportStatus.Unsupported, comparison.Support.Status);
        Assert.Null(comparison.QualifiedComparer);
        Assert.IsType<GraphQueryException>(error);
        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_UnknownAliasComparison_DoesNotDisableTheNativeLocalKeyQueryRoute(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "unknown"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var equal = await NativeEqualAsync(context, "same", "SAME", "utf8mb4_unicode_ci", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO ReferenceTextNodes (Id, GraphId) VALUES (17, {0})",
            new object[] { "same" },
            cancellationToken);

        await using var consumer = database.CreateContext();
        await using var transaction = await consumer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = consumer
            .Graph<TextGraph>()
            .InGraph(new TextKey("SAME"));

        using var observation = database.Probe.Observe();

        // Act
        var exists = await graph.ContainsNodeAsync(17, cancellationToken);

        // Assert
        Assert.True(equal);
        Assert.True(exists);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("ReferenceTextNodes", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    internal static void Configure(
        ModelBuilder model,
        string profile,
        string noPad = "utf8mb4_nopad_bin"
    )
    {
        model
            .Entity<TextInstance>()
            .ToTable("ReferenceTextInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextNode>()
            .ToTable("ReferenceTextNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextEdge>()
            .ToTable("ReferenceTextEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        ConfigureKey(
            model
                .Entity<TextInstance>()
                .Property(row => row.Id),
            profile.StartsWith("preferred-missing", StringComparison.Ordinal)
                ? "unknown"
                : profile,
            noPad);

        ConfigureKey(
            model
                .Entity<TextNode>()
                .Property(row => row.GraphId),
            true switch
            {
                _ when profile is "inherited" => "unknown",
                _ when profile.StartsWith("preferred-missing", StringComparison.Ordinal) => "provider",
                _ => profile,
            },
            noPad);

        ConfigureKey(
            model
                .Entity<TextEdge>()
                .Property(row => row.GraphId),
            profile switch
            {
                "inherited" => "unknown",
                "preferred-missing-conflict" => "wrong",
                "preferred-missing" => "provider",
                _ => profile,
            },
            noPad);

        if (profile is "inherited")
        {
            model
                .Entity<TextNode>()
                .HasOne<TextInstance>()
                .WithMany()
                .HasForeignKey(row => row.GraphId);

            model
                .Entity<TextEdge>()
                .HasOne<TextInstance>()
                .WithMany()
                .HasForeignKey(row => row.GraphId);
        }

        if (profile is "conflict")
        {
            ConfigureKey(
                model
                    .Entity<TextEdge>()
                    .Property(row => row.GraphId),
                "wrong");
        }

        model.HasGraph<TextGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<TextInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<TextNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<TextEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigureKey(
        PropertyBuilder<TextKey> property,
        string profile,
        string noPad = "utf8mb4_nopad_bin"
    )
    {
        property
            .HasConversion(value => value.Value, value => new TextKey(value))
            .HasMaxLength(32)
            .UseCollation(
                profile is "nopad"
                    ? noPad
                    : "utf8mb4_unicode_ci");

        if (profile is "model")
        {
            property.Metadata.SetValueComparer(
                new ValueComparer<TextKey>(
                    (left, right) => TextKey.Normalize(left.Value) == TextKey.Normalize(right.Value),
                    value => TextKey
                        .Normalize(value.Value)
                        .GetHashCode(),
                    value => value));
        }
        else if (profile is not "unknown")
        {
            var exact = profile is "nopad" or "wrong";
            property.Metadata.SetProviderValueComparer(
                exact
                    ? new ValueComparer<string>(
                        (left, right) => left == right,
                        value => value.GetHashCode(),
                        value => value)
                    : new ValueComparer<string>(
                        (left, right) => left == right
                            || (left != null
                                && right != null
                                && TextKey.Normalize(left) == TextKey.Normalize(right)),
                        value => TextKey
                            .Normalize(value)
                            .GetHashCode(),
                        value => value));
        }
    }

    private static async Task<bool> NativeEqualAsync(
        NativeContext context,
        string left,
        string right,
        string collation,
        CancellationToken cancellationToken
    )
    {
        // WHY: Actual source-column lookup and uniqueness are the oracle, rather than another
        // expression using Graph's comparer or merely assuming the migration's declared collation.
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            var first = command.CreateParameter();
            first.ParameterName = "@left";
            first.Value = left;
            command.Parameters.Add(first);
            var second = command.CreateParameter();
            second.ParameterName = "@right";
            second.Value = right;
            command.Parameters.Add(second);
            command.CommandText = """
            SELECT COLLATION_NAME FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ReferenceTextInstances' AND COLUMN_NAME='Id'
            """;

            var actualCollation = await command.ExecuteScalarAsync(cancellationToken);
            Assert.Equal(collation, Assert.IsType<string>(actualCollation));
            command.CommandText = "INSERT INTO ReferenceTextInstances (Id) VALUES (@left)";
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = "SELECT COUNT(*) FROM ReferenceTextInstances WHERE Id=@right";
            var count = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);

            command.CommandText = "INSERT INTO ReferenceTextInstances (Id) VALUES (@right)";

            if (count == 1)
            {
                var duplicate = await Record.ExceptionAsync(async () =>
                    await command.ExecuteNonQueryAsync(cancellationToken));

                Assert.Equal(
                    1062,
                    Assert.IsType<MySqlException>(duplicate)
                        .Number);
            }
            else
            {
                Assert.Equal(0, count);
                Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
            }

            return count == 1;
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Limits the opaque Host comparison assertion to this finite independently checked test domain.</summary>
    public readonly record struct TextKey
    {
        public TextKey(
            string value
        )
        {
            if (value is not ("same" or "SAME" or "Caf\u00e9" or "CAFE" or "a" or "a " or "b" or "B"))
            {
                throw new ArgumentException("This test key belongs to a finite declared domain.", nameof(value));
            }

            Value = value;
        }

        public string Value { get; }

        public static string Normalize(
            string value
        ) => value switch
        {
            "same" or "SAME" => "SAME",
            "Caf\u00e9" or "CAFE" => "CAFE",
            "a" or "a " => "A",
            "b" or "B" => "B",
            _ => throw new ArgumentException("Outside the declared comparison domain.", nameof(value)),
        };
    }

    /// <summary>Defines one converted-text graph scope without imposing a CLR graph interface on entities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextGraph : GraphAccess<TextKey, long> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TextInstance
    {
        public TextKey Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TextNode
    {
        public long Id { get; set; }
        public TextKey GraphId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TextEdge
    {
        public long Id { get; set; }
        public TextKey GraphId { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
