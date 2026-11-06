# Maintained adjacency and direct access comparison

## Runtime and allocation evidence

The [BDN measurement contract](../../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)
defines separate .NET 10 runtime/allocation workloads. Build/discovery, Dry
execution and repeated measurements are separate evidence gates; see the
[current repair status](../review-remediation.md#review-04-follow-up). xUnit retains structural and
correctness controls. Historical tables retain their source scope; superseded
one-shot timing/GC samples do not justify a performance ranking or decision.

The maintained adjacency now has productive readers and coordinated local/Host writers.
It remains an explicitly mapped candidate. Direct authoritative-edge access remains the reference.
The comparison measures the complete public operation, including qualification and native IO.
It does not select a universal winner from an indexed lookup microbenchmark.

## Measurement scope: pre-remediation baseline

**PRE-REMEDIATION BASELINE:** All numerical tables and run summaries below
retain their original step-3/step-7 source scope. In particular, the 48-node
portable Host-save values 6,782/14,625 PostgreSQL executions and 3,987/9,012 SQLite
statement starts describe the older complete-population path, before the
November 3 incremental Host-save and native-query repair. They are not current
repaired costs.

The integration contract below remains useful, while execution evidence for the
repaired source is separated in [scalability and actual SCIM workloads](scalability.md).
That page records a completed local SCIM comparison and four corrected
MariaDB 10k/100k cases, with other-provider and complete-suite qualification
separately pending. Historical functional passes do not establish efficient
large-neighbor query work or an invisible application footprint.

## Using the integrated storage path

An existing graph mapping opts into maintained adjacency through
`graph.Adjacency(storage => storage.ToTables("MembershipAdj"))`. The existing mapped Host node
and edge entities remain authoritative. Omitting that mapping retains direct access without the
extra tables or read qualification. Use ordinary EF migrations to install the configured schema
and its declared indexes, then call explicit `RebuildAsync` at an initialization/maintenance boundary.

With that mapping and a typed access `MembershipGraph` already configured, a normal application
sequence uses the existing Host-owned transaction and save boundary. This is
the MariaDB/MySQL form; other adapters use their
[qualified isolation](../provider-quickstart.md#read-and-write-isolation):

```csharp
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.RepeatableRead, cancellationToken);
var graph = context.Graph<MembershipGraph>().InGraph(directoryId).Structural();

context.Add(membership);
await context.SaveGraphHostChangesAsync(
    token => context.SaveChangesAsync(token), cancellationToken);
var reachable = await graph.CanReachAsync(memberId, groupId, cancellationToken);

await transaction.CommitAsync(cancellationToken);
```

The Host save has already updated the original and every retained compatible adjacency generation
when the read begins. Graph performs no automatic save, commit, retry or tracker refresh. Relevant
ordinary `SaveChanges` without coordination rejects; unrelated unselected writes keep their normal
path. Coordinate subsequent use of tracked entities after direct Graph mutations as before.

In this native MySQL/MariaDB initialization profile, a new mapped instance is first
saved through the coordinated boundary without initial
children, then explicitly rebuilt, then populated. The first save creates no certified adjacency
header. Missing coverage on an existing owner is an explicit maintenance prerequisite, not an empty
graph and not an invitation to recreate a lost generation during ordinary reads or writes.

## Reproduction and inputs

[GraphAdjacencyComparisonTests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.cs)
uses the existing Testcontainers fixture, an isolated database per case, UTF-8/native mapped
comparison and MariaDB 12.3 by default. The actual server version is emitted with each result.
All projects target .NET 10. There are no elapsed-time or allocation pass/fail thresholds.

```sh
dotnet build Doka.EntityFrameworkCore.Graph.slnx -c Release --no-restore
dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj \
  -c Release --no-build --no-restore \
  --filter FullyQualifiedName~GraphAdjacencyComparisonTests \
  --logger 'trx;LogFileName=adjacency-comparison.trx'
```

The fixed inputs are a 16-node/15-edge directed chain, an 8-node/10-edge branching graph with a
cycle, and an 8-node/7-edge chain with broad converted Unicode canonical keys. All have scope 7.
Each runs directly and with native, compact-node-requested, compact-original-requested and both
compact-requested layouts. Suitable narrow physical Host locators are deliberately retained;
requesting compact references does not force an unnecessary private mapping table.

Each workload uses public pair reachability in both directions and shortest path, cold/warm reads,
local shortcut insertion/removal, actual EF Host insertion/deletion, and final reads. The narrow
workloads also replace Host endpoints. Adjacency workloads explicitly rebuild before reads and
again after changes, retaining the previous generation. Functional results, original row counts,
generated outputs, reader cleanup and actual arc-consuming SQL are assertions.

One explicit Host RepeatableRead transaction contains each workload and is committed by the test.
The same explicit transition budget selects the qualified database-workset pair route for both
layouts. Comparing direct native recursion with adjacency worksets would confound the layout
comparison. Path reconstruction uses its existing cursor route in both cases.

Five additional lock cases complete a local insertion under an open Host transaction, then attempt
to update an unrelated existing original's payload in another session. A separate session observes
the native lock-wait relation until completion or an actual wait edge. Both writers are joined and
rolled back before fixture cleanup. An explicitly configured operator watchdog may bound liveness; no hidden deadline asserts performance.

## Measurement boundaries

Each `ADJACENCY_COMPARISON` result contains:

- Actual command, locking-command, parameter and SQL-character counts for every stage, plus
  explicitly named commands-starting-with-DML counts. The latter are not a complete DML statement
  total: EF can bundle DML behind session settings. Raw native `Com_insert/update/delete` and
  `Com_stmt_execute` counters remain separate because prepared execution has different accounting.
- Same-session native question, select/write, handler, temporary-table, row and wire-byte deltas.
  The ending `SHOW SESSION STATUS` contributes to Questions/wire-byte deltas and is explicitly included.
- Structural operation spans without elapsed-time, GC allocation or process-memory sampling.
  Runtime and allocation attribution belongs to the isolated BDN cases.
- Host object constructions/materializations; read stages assert zero for both.
- Exact row counts for every actual table after maintenance, including retained generations, and
  native reported data/index bytes. InnoDB allocation estimates are not exact live payload sizes.
- Actual index columns/order/uniqueness/prefixes and `EXPLAIN FORMAT=JSON` for an observed persistent
  edge-candidate query. Configured adjacency requires that query to contain its actual arc table.
  Both the selected SQL and plan are emitted; temporary frontier tables are not explained after disposal.

`ADJACENCY_LOCK_COMPARISON` separately records the actual native wait observation. A single schedule
does not establish universal fine-grained locking or deadlock freedom. Initial schema/seed costs,
initial build, per-mutation upkeep and retained-generation rebuild are distinguishable from reads.

This bounded workload does not measure isolated per-Graph peak working memory, server buffer-pool
residency or large-scale saturation. Exact row counts and process allocation totals cannot substitute
for those measurements. It also does not settle the separate broad-key representation studies where
no suitable narrow Host locator exists. The [full comparison program](../delivery-providers.md)
retains those obligations; no new profiler or test-only production hook is introduced here.

## Consequences for the storage candidate

Scope of the following measurements: **PRE-REMEDIATION BASELINE**.

The matched 2026-11-01 MariaDB 12.3.3 run passed all 20 cases. The table below uses native adjacency
and the direct reference. All four adjacency settings produced the same command counts and exact
row totals on these inputs, since suitable narrow Host locators avoid additional private maps.
"Warm read" contains three public operations: forward/reverse reachability and shortest path.

| Input | Layout | Warm-read commands | Local-add commands | Host-insert commands | Exact stored rows after retained rebuild |
| --- | --- | ---: | ---: | ---: | ---: |
| Chain, 16 nodes / 15 edges | Direct | 254 | 47 | 1 | 32 |
| Chain, 16 nodes / 15 edges | Native adjacency | 260 | 105 | 50 | 65 |
| Branch/cycle, 8 nodes / 10 edges | Direct | 110 | 47 | 1 | 19 |
| Branch/cycle, 8 nodes / 10 edges | Native adjacency | 116 | 105 | 50 | 42 |
| Broad converted keys, 8 nodes / 7 edges | Direct | 136 | 47 | 1 | 16 |
| Broad converted keys, 8 nodes / 7 edges | Native adjacency | 142 | 105 | 50 | 33 |

The unselected direct Host insert forwards the real EF save; maintained adjacency requires actual
scope/generation/row qualification and upkeep. Two extra commands per edge-reading operation are
the generation join and derived transactional qualification. Initial build/rebuild are additional
costs: for the narrow chain, native adjacency used 126/194 commands respectively. Every operation's
native counter, transport and parameter observations remain available in the TRX output.

All direct workloads ended with three tables; the adjacency workloads had six, including two
retained generations. Physical allocation depends on native page and index layout; these
functional controls do not establish live payload size or large-graph scaling.

The unrelated-original lock case observed a real native wait behind the direct writer's
`NativeEdges` range. No such wait was observed for the four adjacency variants in that schedule.
The actual nonlocking adjacency candidate EXPLAIN starts with the arc relation and resolves the
original by its primary key; the small-chain optimizer chose an existing scoped arc index and
filtered generation/endpoint. It did not demonstrate a universally optimal outgoing-index plan.
The configured outgoing/incoming indexes remain in the emitted native index inventory.

Generation qualification and the correlated adjacency predicate add read work. Adjacency adds
scope/generation/arc rows, indexes and atomic write/rebuild work. Its logical guards can reduce the
physical protection scope compared with the direct writer's broader source range. These effects
must be assessed together for the application workload; maintained adjacency is not automatically
a read-throughput improvement when originals already have useful endpoint indexes.

The read qualifier shares one scoped header/generation join, with complete document verification,
and performs no writer locking. It does not cache database coverage across operations. Host saves
reconcile actual changed originals and affected incident/dependency domains rather than rebuilding
all derived state after every save. [D-049](../decisions/D-049-integrated-adjacency-reads-and-host-writes.md)
records the shared ownership, ordering and explicit new-instance activation contract.

The additional [complete identity comparisons](identity-layouts.md) exercise broad physical
node/original keys without numeric Host locators, actual private compact maps, scoped alias
identity, lifecycle/rollback, and native canonical undirected signatures versus directed pair guards.
Their native execution status is recorded separately from the 2026-11-01 results above.

The pre-remediation step-7 MariaDB 12.3.3 run passed all 53 layout/identity comparison
cases. The genuinely broad-key 48-node chain retains 96 total rows direct, 287
with native adjacency and 477 with both compact roles. Warm reads use 736
commands direct and 742 in each adjacency layout. Distinct indexes total 5/17/27;
retained rebuilds add 556/1,722 commands for native/both. Allocation observations
are not portable performance guarantees or exact live payload measurements.

The pre-remediation PostgreSQL 15-18 and SQLite file/memory comparison classes passed
72/72 cases within that full portable run of 1,710/1,710 with no skips. Native
ADO observation supplemented the EF subset. At 48 nodes, Host add uses 2,256
EF-observed commands / 6,782 PostgreSQL native executions for native adjacency;
both compact roles use 4,929 / 14,625. SQLite observes 3,987 / 9,012 native statement
starts respectively. The direct Host save uses one EF command / three native
executions or statement starts. These substantial baseline costs prompted R-29; they are not a measurement of
the repaired local Host-save path.

In that run, all layouts invoked the same Host-save API, but their obligations differed: direct
without selected proofs/adjacency forwards ordinary EF persistence, while the
maintained path protects, validates and publishes complete derived state. The
baseline had already removed one duplicate before-population scan, while still
performing a complete before audit. The later incremental repair changes that
local impact path; its own affected-corruption and rollback evidence is separate. Native counters
include direct ADO work which EF interception missed. PostgreSQL command
executions and SQLite statement starts are different units; neither is an
automatic round-trip count. Native protocol bytes, schema/seed costs, retained
rebuild and complete table/index allocations are reported separately.

The [complete identity result](identity-layouts.md#executed-mariadb-result)
contains matched read/write/Host-save/rebuild, actual table/index/map and native
allocation totals, repeated lifecycle evidence and the concrete shared-owner
mapping-change example. Those results preserve complete original witnesses,
scoped aliases, independent parallel edges, node reintroduction and Host rollback.
They support explicit workload-based selection and retaining the direct
reference. The bounded lock observation remains one native schedule. Whole-process
memory samples cannot establish isolated Graph peak memory or rank layouts.

Baseline executed counts and bounded outcomes remain in the
[qualification ledger](../coverage.md). Current repair and large-workload status
are separated on the [scalability page](scalability.md). Remaining provider and product obligations retain their
own status in the [delivery matrix](../delivery-matrix.md).
