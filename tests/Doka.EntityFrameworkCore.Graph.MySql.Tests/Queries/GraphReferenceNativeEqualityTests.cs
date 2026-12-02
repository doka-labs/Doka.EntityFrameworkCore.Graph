namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Uses native SQL as the independent oracle for pure graph-instance reference comparison.</summary>
public sealed partial class GraphReferenceNativeEqualityTests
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
    public sealed class TextGraph : GraphAccess<TextKey, long>;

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
