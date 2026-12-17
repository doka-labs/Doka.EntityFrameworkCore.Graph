# SCIM membership consumer

## Run

With .NET 10 and Docker running, choose this project in Rider and click **Run**, or:

```sh
dotnet run --project samples/Doka.Graph.Scim.Consumer
```

[Program.cs](Program.cs) runs [ScimMembershipDemo](ScimMembershipDemo.cs), starts
its own MariaDB 12.3, saves a new directory, initializes Graph's private proofs and
adjacency, then populates resources and memberships through a coordinated Host save.
It prints direct/inherited groups, removes one
alternative membership path, displays journal effects and rolls the Host
transaction back. A fresh context shows the restored memberships and empty journal.
It then removes the same membership as a tracked row under a write-set guard,
shows that a save with an unapproved change is rejected, and rolls back again.
See [execution options](../README.md) for external servers and cancellation.

This .NET 10 example consumes only public Graph and EF APIs. The accompanying
`Doka.EntityFrameworkCore.Graph.Consumer.Tests` assembly has no friend access
to any Graph package. It exercises the actual mapped MariaDB provider.

`ScimMembershipGraph` describes direct membership from a typed subject to its
containing Group. Subjects can be Users, Groups, Devices or EndpointApps.
`ScimResourceKey` preserves the original opaque string ID and resource kind.
`ScimDirectory` isolates a tenant/source pair and owns its lifetime. Host
entities do not inherit from Graph access types.

The sample's MariaDB mapping uses `utf8mb4_nopad_bin` for opaque identifiers
and `utf8mb4_unicode_ci` for display values. Case and trailing spaces therefore
remain significant in identifiers. Its narrow physical keys are separate
from logical resource identity. GUID directory keys use explicit string
conversion. No UUID interpretation is applied to SCIM wire IDs.

## Query and mutation

Configure Doka's provider with `provider.UseGraphs()` and use the normal EF
migration/schema workflow. The model includes its required indexes, private
version/incarnation proofs and explicitly configured maintained adjacency.
When introducing Graph over existing Host rows, initialize their private
proofs and explicitly rebuild derived storage through `Maintenance()`.
Graph writes and coordinated Host saves then maintain the proofs and adjacency
of the nodes and edges they insert and delete atomically.

```csharp
await using var transaction = await context.Database.BeginTransactionAsync(
    context.Graph<ScimMembershipGraph>().InGraph(directoryId).Mutations().RequiredIsolation,
    cancellationToken);

var memberships = new ScimMembershipService(context);
var user = new ScimResourceKey(ScimResourceKinds.User, opaqueUserId);
var direct = await memberships.DirectGroups(directoryId, user)
    .OrderBy(group => group.Value)
    .ToListAsync(cancellationToken);

var inherited = await memberships.TransitiveGroups(directoryId, user)
    .Where(group => group.Display.StartsWith("Engineering"))
    .OrderBy(group => group.Value)
    .ToPageAsync(new GraphPageRequest.Offset(0, 50, IncludeCount: true),
        cancellationToken);

await memberships.ChangeAsync(directoryId, user, opaqueGroupId, add: true,
    operationId, beforeSave: null, cancellationToken: cancellationToken);
await transaction.CommitAsync(cancellationToken);
```

The Host supplies the compatible read/write transaction and owns commit.
Graph does not automatically save tracked entities. `ChangeAsync` explicitly
coordinates its one Host save within the graph mutation group.
Rollback restores database state. After a failed callback the Host must also
coordinate its tracked entries or discard that unit of work; Graph does not
restore or refresh EF tracking state automatically.

### Two ways to change a membership

The sample changes a direct membership in two ways. Both request the same
delta and produce the same revisions and journal entries
([ScimRepresentationRevisions](ScimRepresentationRevisions.cs)).

| Way | Who writes the edge | Use it when |
| --- | --- | --- |
| [`ScimMembershipService.ChangeAsync`](ScimMembershipService.cs) | Graph, with `AddEdgeAsync` or `RemoveAsync` in `ExecuteAsync` | Graph owns the write of the edge |
| [`ScimTrackedMembershipService.SaveAsync`](ScimTrackedMembershipService.cs) | the application, as a tracked `ScimMembership` row saved through `SaveChangesAsync` on the capture | the application keeps its own rows and checks what a save writes |

In the second way, [`ScimWriteSetGuard`](ScimWriteSetGuard.cs) implements
`IGraphSaveCommandsInterceptor`. The service approves exactly one membership
change, and the guard then accepts only that row, new revisions and journal
entries of the same directory:

```csharp
var guard = new ScimWriteSetGuard();
var options = new DbContextOptionsBuilder<ScimGraphContext>()
    .UseMySql(connectionString, version, provider => provider.UseGraphs())
    .AddInterceptors(guard)
    .Options;

await using var context = new ScimGraphContext(options);
var memberships = new ScimTrackedMembershipService(context, guard);
await memberships.SaveAsync(directoryId, user, opaqueGroupId, add: true,
    operationId, cancellationToken);
```

Graph calls the guard once before the first command of every save and before
every command batch with the entries of that batch. Any other tracked change
fails the save before its first command, and the transaction stays usable.
While the guard is registered, Graph also rejects a save whose EF Core command
services are replaced, so no command bypasses it
([checking what a save sends](../../docs/guides/provider-setup.md#checking-what-a-save-sends)).
This sample maps a maintained adjacency and composite node keys, so
`SaveChangesAsync` computes its exact delta with the full comparison
([delta of one save](../../docs/performance/scalability.md#delta-of-one-save)).

### Directory-scoped lookups

`ScimMembershipService` binds Graph operations with `InGraph(directory)`.
For an independent EF lookup by membership, include the same directory
explicitly. The physical primary key in this sample is `StorageId`. To find
a membership by its business identity, use all four coordinates:

```csharp
var membership = await context.Memberships.AsNoTracking().SingleOrDefaultAsync(
    row => row.DirectoryId == directoryId
        && row.SubjectKind == ScimResourceKinds.User
        && row.SubjectId == opaqueUserId
        && row.GroupId == opaqueGroupId,
    cancellationToken);
```

The same user and group IDs can occur in another directory. Omitting
`DirectoryId` also risks scanning unrelated memberships. See
[edge lookups and indexes](../../docs/guides/migrations.md#edge-lookups-and-indexes)
for guidance on queries that deliberately span graph instances.

### Membership views

`DirectGroups` is the default direct view. `TransitiveGroups` is an explicit
selection. Both filter and join in the database. Transitive output is
deduplicated, terminates cycles and retains direct-membership precedence.
Removing one alternative path does not revoke an otherwise reachable Group.
The example contains no consumer-side graph traversal.

`ChangeAsync` requests both direct changes and the exact beginning-to-end
reachability delta. A changed direct edge updates its containing Group's
representation. Affected non-Group subjects receive new representation
revisions when their transitive membership changes. Directness changes also
update the subject even if reachability is unchanged. The Host saves these
revisions and journal entries within the same rollback boundary. A no-op
creates no journal event. Journal delivery and HTTP ETags remain Host concerns.
Effect reading uses bounded batches; representation reads group at most 128
opaque IDs per native query. The example retains distinct affected IDs and
Host tracked revisions/journal rows until its explicit save. Revision is an
EF concurrency token, so a stale Host representation cannot silently overwrite
another writer's revision.

The SCIM journal above records application events. Graph's optional
[MariaDB and MySQL change journal](../../docs/performance/scalability.md#optional-change-journal)
tracks touched coordinates inside a transaction. This sample uses converted
directory IDs and composite node keys, so it uses the full comparison for
reachability deltas. Enabling capture requires a different physical mapping.

The example implements this Graph integration boundary. SCIM HTTP parsing,
authorization, mapping policies and protocol responses belong to the SCIM
application. The distinction between direct stored membership and derived
User groups follows [RFC 7643 sections 4.1.2 and 4.2](https://www.rfc-editor.org/rfc/rfc7643.html).
Representation-version ownership is described in
[RFC 7644 section 3.14](https://www.rfc-editor.org/rfc/rfc7644.html).

## Verify the actual demonstration

The public `ScimMembershipDemo.RunAsync` entry accepts an empty caller-owned schema,
the native server version, a borrowed `TextWriter`, and an explicit
`CancellationToken`. The console entry uses that same scenario. Consumer
tests invoke it directly with isolated databases and check its reported
results and final database state; they do not substitute an independently
seeded service scenario for the demo. The fresh-process startup check of the
tooling test project continues to check Docker client initialization.
