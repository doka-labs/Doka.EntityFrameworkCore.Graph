# Family tree public consumer

## Run

With .NET 10 and Docker running, choose this project in Rider and click **Run**, or:

```sh
dotnet run --project samples/Doka.Graph.FamilyTree.Consumer
```

[Program.cs](Program.cs) runs [FamilyTreeDemo](FamilyTreeDemo.cs), starts its own
MariaDB 12.3, creates and seeds the family diamond, prints actual query results,
removes one parentage and demonstrates Host rollback. It cleans up on exit.
See [execution options](../README.md) for external servers and cancellation.

This .NET 10 example maps existing Host people and direct parentage through
the public Graph API. `FamilyTreeGraph : GraphAccess<Guid, Guid>` is a separate
access type. `Person` remains an ordinary EF entity. Family and person IDs use
plain `Guid`; an application can choose its own ID types separately.

The complete [Host mapping](FamilyTreeContext.cs), entities ([family](Family.cs),
[person](Person.cs), [parentage](Parentage.cs)) and [service](FamilyTreeService.cs)
are compiled example code. The project
references the common EF Graph package and selects the MySQL/MariaDB adapter in
its executable startup. The mapping and service still accept a Host-configured
native provider and matching Graph adapter through `DbContextOptions<FamilyTreeContext>`.
GUIDs reuse that provider's existing EF mapping.

## Model and direction

Every family is one graph instance. A person's complete identity contains the
family and local person ID. Explicit Host foreign keys keep both endpoints of
a parentage relation inside that family. The simple directed edge points from
parent to child. Its primary key is `(FamilyId, ParentId, ChildId)`, so no extra
edge ID or generation mechanism is required.

For this family diamond:

```text
          grandparent
          /        \
     firstParent  secondParent
          \        /
           sharedChild       isolatedPerson
```

`ParentsOf(sharedChild)` returns the two parents. `AncestorsOf(sharedChild)`
returns both parents and the grandparent once. `DescendantsOf(grandparent)`
returns the same shared child once. The isolated person remains a participating
node with empty relationship sets. Parentage is stored once per direct relation;
Graph owns traversal, duplicate elimination and original-edge witnesses.

The example uses authoritative Host relations directly. The Host applies its
normal EF migration workflow, including the Graph mapping's native index
conventions. Domain validation and authorization remain Host responsibilities.

## Create Host data and direct parentage

Configure the chosen provider's `UseGraphs()` adapter when constructing
`options`. The code below uses a Host RepeatableRead transaction appropriate
for the default MariaDB integration; other providers use their qualified Host
isolation. Schema creation/migration belongs to the Host startup/deployment
boundary.

```csharp
var familyId = Guid.NewGuid();
var grandparentId = Guid.NewGuid();
var firstParentId = Guid.NewGuid();
var secondParentId = Guid.NewGuid();
var childId = Guid.NewGuid();
var isolatedId = Guid.NewGuid();

await using (var host = new FamilyTreeContext(options))
await using (var transaction = await host.Database.BeginTransactionAsync(
    IsolationLevel.RepeatableRead, cancellationToken))
{
    host.Families.Add(new Family { Id = familyId, Name = "Our family" });
    host.People.AddRange(
        new Person { FamilyId = familyId, Id = grandparentId, DisplayName = "Grandparent" },
        new Person { FamilyId = familyId, Id = firstParentId, DisplayName = "First parent" },
        new Person { FamilyId = familyId, Id = secondParentId, DisplayName = "Second parent" },
        new Person { FamilyId = familyId, Id = childId, DisplayName = "Shared child" },
        new Person { FamilyId = familyId, Id = isolatedId, DisplayName = "Isolated person" });

    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
    var family = new FamilyTreeService(host);
    await family.AddParentageAsync(familyId, grandparentId, firstParentId, cancellationToken);
    await family.AddParentageAsync(familyId, grandparentId, secondParentId, cancellationToken);
    await family.AddParentageAsync(familyId, firstParentId, childId, cancellationToken);
    await family.AddParentageAsync(familyId, secondParentId, childId, cancellationToken);
    await transaction.CommitAsync(cancellationToken);
}
```

The save is explicit. Each Graph mutation maintains its own database effects
inside the supplied Host transaction. Returning a mutation receipt does not
commit that transaction or synchronize tracked objects.

## Read and remove one relation

```csharp
await using var context = new FamilyTreeContext(options);
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.RepeatableRead, cancellationToken);
var family = new FamilyTreeService(context);

var ancestors = await family.AncestorsOf(familyId, childId)
    .ToListAsync(cancellationToken);
var people = await family.AncestorPeople(familyId, childId)
    .OrderBy(person => person.DisplayName)
    .ToListAsync(cancellationToken);

var graph = context.Graph<FamilyTreeGraph>().InGraph(familyId).Structural();
var shortest = await graph.PathsBetween(grandparentId, childId)
    .ShortestAsync(cancellationToken);

await family.RemoveParentageAsync(familyId, firstParentId, childId, cancellationToken);
var remainingParents = await family.ParentsOf(familyId, childId)
    .ToListAsync(cancellationToken);

await transaction.RollbackAsync(cancellationToken);
```

`ancestors` contains typed bound references. `people` explicitly requests
no-tracking Host objects. After the selected removal, the second parent's
relation remains; Host rollback restores the first relation as well. A fresh
Host context can read the restored state independently.

Use the service's bound-reference addition overload when references originate
from previous Graph results. It calls Graph's `NodeKey(reference)` operation
to retain complete definition/store/family validation before using local keys.
A reference from another family is rejected even if its local GUID also exists
in the destination family. Missing required people produce a distinguishable
`GraphReferenceException` with node role.

## Executable acceptance

The public-only [family consumer tests](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/FamilyTreeConsumerTests.cs)
exercise the same input on the selected MySQL/MariaDB profiles. Their
[structural path cases](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/FamilyTreeConsumerTests.Paths.cs)
also call exact and exploratory reachability/path terminals, check full original
witnesses, reverse absence, zero-edge reflexive paths, required missing targets
and explicit undecided budget stops.

The [portable family
tests](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Consumers/ProviderFamilyTreeConsumerTests.cs)
reuse the same Host seed on selected PostgreSQL and SQLite profiles, with the
existing bounded SQL Server qualification policy. Tests and source availability
remain distinct from executed native results.

## Verify the actual demonstration

The public `FamilyTreeDemo.RunAsync` entry accepts an empty caller-owned schema,
the native server version, a borrowed `TextWriter`, and an explicit
`CancellationToken`. The console entry uses that same scenario. Consumer
tests invoke it directly with isolated databases and check its reported
results and final database state; they do not substitute an independently
seeded service scenario for the demo. The fresh-process startup check of the
tooling test project continues to check Docker client initialization.
