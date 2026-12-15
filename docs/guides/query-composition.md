# Compose reachability with a Host query

Use `ComposeGraph` when the Host drives a search and needs a graph relation
inside a join, a correlated `Any` or an ordering. For a single existence
predicate, `GraphWhereExists` can also use the specialized existential plan.
Use [the adapter's read isolation](provider-setup.md#read-and-write-isolation)
for the entire call.

The [SCIM sample](../../samples/Doka.Graph.Scim.Consumer/README.md) uses edges from members to groups. Both
sources use the same context and inventory. Project reference keys to
scalar fields before composing the EF Core expression.

```csharp
var pairs = db.Graph<ScimMembershipGraph>()
    .InGraph(directoryId)
    .Structural()
    .ConnectionsTo(node => node.Key.Kind == ScimResourceKinds.Group && node.Key.Id == groupId)
    .IncludingCyclicSelfPairs()
    .Where(pair => pair.Source.Key.Kind == ScimResourceKinds.User)
    .Select(pair => new { Member = pair.Source.Key.Id, pair.IsDirect });

var users = db.Resources
    .AsNoTracking()
    .Where(user => user.DirectoryId == directoryId && user.Kind == ScimResourceKinds.User);

var result = users.ComposeGraph(
    pairs,
    (rows, paths) => rows
        .Where(user => paths.Any(path => path.Member == user.Id && !path.IsDirect))
        .OrderBy(user => user.DisplayName)
        .ThenBy(user => user.Id)
        .Skip(offset)
        .Take(pageSize));

var page = await result.ToListAsync(cancellationToken);
var count = await users
    .ComposeGraph(
        pairs,
        (rows, paths) => from user in rows
                         join path in paths on user.Id equals path.Member
                         where !path.IsDirect
                         select user.Id)
    .LongCountAsync(cancellationToken);
```

The graph supplies one row per reachable pair. A direct edge wins over any
indirect path. A self pair requires a positive path under the cyclic option.
Apply traversal predicates to the graph scope before selecting pairs.
Apply search conditions to the Host query or the composed expression.
Use a unique final sort key when paging. Joins can change multiplicity, so
the result does not inherit the graph's seek identity.

The expression receives two query roots and must use both. Build the Host
source before composing, use only the supplied roots in the expression and
leave tracking and filter overrides disabled. A borrowed root cannot be
returned as a result property. Graph checks the final query's dependencies.

On MySQL, use installed worksets if one expression references the graph
input more than once, for example two correlated `paths.Any(...)` checks.
MySQL cannot reopen a temporary table twice in one statement. Graph rejects
this shape during composition with `UnsupportedCombination` before allocating
a workspace. A single graph reference works with either storage mode.
MariaDB, PostgreSQL, SQLite and SQL Server do not have this Graph restriction.

Each terminal prepares its own exact graph relation under the normal
provider rules, execution budgets and cancellation token. EF executes the
composed output in one query after preparation. Preparation can require
multiple SQL commands and a temporary workspace. A restricted recursive
plan can fall back to complete frontier expansion. This avoids publishing
a truncated prefix. No permanent closure or client-side pair list is
required. Restrict anchors where possible because a full closure can
contain a quadratic number of pairs.
