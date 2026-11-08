namespace Doka.Graph.FamilyTree.Testing;

/// <summary>Supplies one public-consumer family diamond shared by native provider acceptance fixtures.</summary>
internal static class FamilyTreeConsumerScenario
{
    internal static readonly Guid FamilyId = new("11111111-1111-1111-1111-111111111111");
    internal static readonly Guid OtherFamilyId = new("22222222-2222-2222-2222-222222222222");
    internal static readonly Guid Grandparent = new("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    internal static readonly Guid FirstParent = new("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    internal static readonly Guid SecondParent = new("cccccccc-cccc-cccc-cccc-cccccccccccc");
    internal static readonly Guid Child = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    internal static readonly Guid Isolated = new("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    internal static readonly Guid Missing = new("ffffffff-ffff-ffff-ffff-ffffffffffff");

    /// <summary>Persists actual Host data through its explicit transaction and coordinated save.</summary>
    internal static async Task SeedAsync(
        FamilyTreeContext host,
        IsolationLevel isolation,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(isolation, cancellationToken);
        host.Families.AddRange(
            new Family
            {
                Id = FamilyId,
                Name = "Primary family",
            },
            new Family
            {
                Id = OtherFamilyId,
                Name = "Other family",
            });

        host.People.AddRange(
            Person(Grandparent, "Grandparent"),
            Person(FirstParent, "First parent"),
            Person(SecondParent, "Second parent"),
            Person(Child, "Shared child"),
            Person(Isolated, "Isolated person"),
            Person(FirstParent, "Other family's parent", OtherFamilyId),
            Person(Child, "Other family's child", OtherFamilyId));

        host.Parentages.AddRange(
            Relation(Grandparent, FirstParent),
            Relation(Grandparent, SecondParent),
            Relation(FirstParent, Child),
            Relation(SecondParent, Child),
            Relation(FirstParent, Child, OtherFamilyId));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // WHY: Tracking is Host-owned. Tests begin with a clean tracker rather than attributing
        // their own seed entities to the later explicit no-tracking Graph projection.
        host.ChangeTracker.Clear();
    }

    private static Person Person(
        Guid id,
        string name,
        Guid? family = null
    ) => new()
    {
        FamilyId = family ?? FamilyId,
        Id = id,
        DisplayName = name,
    };

    private static Parentage Relation(
        Guid parent,
        Guid child,
        Guid? family = null
    ) => new()
    {
        FamilyId = family ?? FamilyId,
        ParentId = parent,
        ChildId = child,
    };
}
