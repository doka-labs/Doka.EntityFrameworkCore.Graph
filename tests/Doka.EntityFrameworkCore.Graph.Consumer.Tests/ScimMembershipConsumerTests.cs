namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises SCIM membership through public Graph APIs from an assembly without friend access.</summary>
public sealed partial class ScimMembershipConsumerTests
{
    private static readonly string[] s_expectedScimMembershipConsumer1 = ["A", "B"];
    private static readonly string[] s_expectedScimMembershipConsumer2 = ["A", "B", "C", "D"];
    private static readonly bool[] s_expectedScimMembershipConsumer3 = [true, true, false, false];
    private static readonly string[] s_expectedScimMembershipConsumer4 = ["B", "C"];
    private static readonly string[] s_expectedScimMembershipConsumer5 = ["C", "D"];

    internal static readonly Guid DirectoryId = Guid.Parse("936e3415-8986-4496-b2bc-e5b6ee75727a");
    internal static readonly ScimResourceKey UserKey = new(ScimResourceKinds.User, "user:'\\opaque");
    private readonly ConsumerDatabaseFixture _fixture;

    public ScimMembershipConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the explicitly selected pinned native database profiles.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                result.Add(target.Alias);
            }

            return result;
        }
    }

    private static ScimResourceKey Group(
        string id
    ) => new(ScimResourceKinds.Group, id);

    internal static async Task SeedAsync(
        ConsumerDatabase database,
        CancellationToken cancellationToken,
        bool alternativePath = true,
        bool directC = false
    )
    {
        await using var context = database.CreateContext();
        var directory = DirectoryId.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO Directories (Id,Tenant,Source,IsActive)
            VALUES ({directory},{"tenant"},{"source"},{true})
            """,
            cancellationToken);

        var resources = new[]
        {
            UserKey,
            Group("A"),
            Group("B"),
            Group("C"),
            Group("D"),
            new ScimResourceKey(ScimResourceKinds.Device, "device:opaque"),
            new ScimResourceKey(ScimResourceKinds.EndpointApp, "app:opaque"),
        };

        foreach (var key in resources)
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
                VALUES ({directory},{key.Kind},{key.Id},{"Display " + key.Id},{1L})
                """,
                cancellationToken);
        }

        List<(ScimResourceKey Subject, string Group)> memberships =
        [
            (UserKey, "A"),
            (UserKey, "B"),
            (Group("A"), "C"),
            (Group("C"), "D"),
            (Group("D"), "C"),
            (resources[5], "C"),
            (resources[6], "D"),
        ];

        if (alternativePath)
        {
            memberships.Add((Group("B"), "C"));
        }

        if (directC)
        {
            memberships.Add((UserKey, "C"));
        }

        // WHY: Read the indexed membership list in seed order while awaiting each native insert.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < memberships.Count; index++)
        {
            var edge = memberships[index];
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO Memberships (DirectoryId,SubjectKind,SubjectId,GroupId)
                VALUES ({directory},{edge.Subject.Kind},{edge.Subject.Id},{edge.Group})
                """,
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var maintenance = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await maintenance.RebuildAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
