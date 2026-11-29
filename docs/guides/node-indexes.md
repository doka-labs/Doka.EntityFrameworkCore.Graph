# Optional node indexes

Named node indexes search or order existing graph references. They do not turn
partitions, red/black colors, or balancing rotations into business nodes or edges.
The normal graph path has no index payload or index IO when no index is configured.

The [executable consumer](../../samples/Doka.Graph.Indexes.Consumer/README.md) includes
`Program.cs`, ordinary Host entities, mapping, coordinated changes, and rollback.
It starts its own MariaDB 12.3 through the existing sample infrastructure.

## Choose storage and visibility explicitly

Each definition selects one storage form and one visibility contract:

| Choice | Contract |
| --- | --- |
| `Process` | Captured index payload belongs to the actual Host context rental. |
| `Database` | Migration-managed typed tables contain the published generation. |
| `Fixed` | Captured membership and values change only on explicit renewal. |
| `Synchronous` | Relevant executed Host and Graph writes maintain the initialized index in the protected work scope. |

There is no automatic hybrid, background refresh, or implicit activation during
an ordinary save. `RefreshAsync` explicitly builds and publishes a complete
generation. `OpenAsync` selects an initialized generation; a missing publication
is an error. An uninitialized synchronous index stays uninitialized on save.

For example, the existing node mapping can add:

```csharp
node.HasKdIndex("nearby", index => index
    .UseStorage(GraphNodeIndexStorage.Database)
    .WithVisibility(GraphNodeIndexVisibility.Synchronous)
    .Where(row => row.Active)
    .Axis(row => row.X)
    .Axis(row => row.Y)
    .ToTables("NearbyPoints", null));

node.HasOrderedIndex<long?>("priority", index => index
    .UseStorage(GraphNodeIndexStorage.Process)
    .WithVisibility(GraphNodeIndexVisibility.Fixed)
    .Key(row => row.Priority)
    .Nulls(GraphNodeIndexNullOrder.First));
```

Index names identify compatible contributions within one graph definition.
The node's complete typed identity remains its identity. A k-d population has
one finite `double` coordinate per declared axis and one point per node.
Distinct nodes may have identical coordinates or equal ordered keys.
Composite ordered keys use the existing typed component mapping.

## Query a captured generation

```csharp
var graph = host.Graph<PointCatalogGraph>().InGraph(7L);
using var spatial = await graph.KdIndex("nearby").RefreshAsync(cancellationToken);
double[] origin = [0, 0];

await foreach (var match in spatial.Nearest(origin, 5)
    .ReadAsync(cancellationToken))
{
    Console.WriteLine(match.Node.Key);
}

using var priority = await graph.OrderedIndex<long?>("priority").RefreshAsync(cancellationToken);
var first = await priority.MinimumAsync(cancellationToken);
```

Spatial queries support nearest, k-nearest, inclusive radius, inclusive
axis-aligned boxes, and explicitly requested read-only `Inspect()` output.
Distance ranking uses the exact mathematical values of the binary coordinates;
the displayed distance is rounded and can overflow to positive infinity.
Box matches have no invented distance. Equal distances use complete node order.

Ordered queries support all entries, equal-key lookup, minimum/maximum,
predecessor/successor by node reference, lower/upper bounds, and ranges with
independent endpoint inclusion. Reverse traversal reverses both sort keys and
node ties. Nullable components require explicit placement. Equal keys preserve
every node. An inverted facade range is an empty set.

Queries expose `ReadAsync`, `CountAsync`, and `ToPageAsync` using the existing
`GraphPageRequest` and `GraphPagePosition` types. Exact totals are optional.
Positions bind to the complete graph, mapping, named index, generation, and
query semantics. They support independent compatible calls and do not renew a
generation. Invalid or foreign positions report `InvalidPosition`.

Named indexes have their own declared population. Select them on an unrestricted
graph scope; traversal predicates and temporal path views are not silently
reinterpreted as index membership.

## Resolve current Host data explicitly

```csharp
var current = spatial.Nearest(origin, 5)
    .ResolveCurrent<CatalogPoint, string?>(point => point.Name);

await foreach (var result in current.ReadAsync(cancellationToken))
{
    // IndexValue belongs to the captured index; Current resolves the present Host view.
    Console.WriteLine(result.Current.IsSpecified ? result.Current.Value : "Missing");
}
```

`ResolveCurrent<TEntity>()` explicitly requests detached entities. The projection
overload requests selected values. Resolution uses bounded native batches,
graph scope, source participation, and Host query filters in the same qualified
read view. Missing current references remain in the result as omitted `Current`
values; a successful null projection is specified null. Unsaved tracked values
are not merged into either the index or the current SQL projection.

## Host ownership, renewal, and release

The Host owns `SaveChanges`, its transaction, savepoints, commit, and retry.
Use the existing `SaveGraphHostChangesAsync` coordination contract for relevant
Host saves. Direct node mutations use the same index maintenance owner. Edge-only
and unrelated data changes do no index work. Multiple relevant changes in a Host
save are coalesced by affected index and graph domain.

The existing native isolation requirements apply: MySQL/MariaDB writes use
`RepeatableRead`; portable writes use the provider's qualified `Serializable`
work scope. Multi-command reads retain the provider's compatible native view.
See [transactions and provider setup](provider-setup.md).

Synchronous process payloads stay local to the Host rental. A small transactional
revision owner detects coordinated changes from other contexts and savepoint
rollback; it contains no persisted point or ordered payload. A stale process
generation is recaptured from the compatible view instead of returned as current.

Failed construction, publication, final validation, or cleanup does not replace
a usable process publication. Provisional child publications unwind with their
existing mutation boundary. Failed-boundary readers are invalidated. Database
generation publication and rollback use the same protected Host transaction.

Dispose snapshot readers explicitly. They borrow the Host rental and do not
authorize overlapping context operations. Old captured values may reference
nodes that have since left the Host; only explicit current resolution claims
current Host data.

Publication automatically removes obsolete database generations that have no
same-rental reader pins, in bounded batches within the protected transaction.
Retained readers keep their generation until disposal; a subsequent publication
can reclaim it. `RetireAsync` explicitly removes a nonactive generation. Dispose
local readers first: their pins reject premature deletion. Other
work units retain their native read view for a complete stream/page operation.
An idle future description is not a durable cross-process lease. Process reader
resources follow disposal and scope lifetime. `DropAsync` ends publication and
removes the index's persisted data without deleting Host nodes.

## Qualification and resource footprint

`InspectSupport(GraphNodeIndexOperation)` reports metadata requirements without
opening a connection. Database ordering uses native mapped scalar semantics.
Managed ordered indexes require a proven matching comparison profile. Unknown
collations or codecs are reported, not approximated with the current CLR culture.
Canonical node tie order is separate from the native ordered-key comparison.
Search operands are captured once through their mapped converter and qualified
native parameter representation. This preserves process/database boundary parity
for microsecond timestamp and time transport, including signed PostgreSQL epoch
arithmetic. Ordinary fine .NET clock values are normalized rather than rejected
for excess tick precision; SQLite keeps the precision its selected mapping
transports. Provider requirements such as PostgreSQL UTC offset constraints
remain explicit input validation.

K-d process generations use compact coordinate/topology arrays. Persistent k-d
queries traverse stored nodes with conservative bounds and exact fallback;
box traversal uses subtree identity ranks instead of materializing every match
to sort it. Persistent ordered queries use native typed indexes and bounded
singleton/range operations.

Renewal and synchronous maintenance currently construct a complete affected
generation. They read the selected population and incur its construction and
write costs; they are not constant-time or logarithmic EF updates. Unaffected
indexes and uninitialized indexes are excluded. Reader stability, rollback,
native command count, retained work, and obsolete-generation removal must be
included when comparing alternatives. Automatic pruning prevents unretained
publications from accumulating an unlimited history; explicit retirement can
reclaim an obsolete generation after its last local reader is disposed.

The [benchmark project](../../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)
contains independent linear/ordered references and actual native maintenance
workloads. Measurement is opt-in. There are no CPU or elapsed-time pass/fail
thresholds. See the [coverage ledger](../evidence/coverage.md) for executed qualification
and the distinction between SQL Server model checks and native execution.
