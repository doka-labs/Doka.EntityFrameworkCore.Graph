# Scalability workloads and actual SCIM Host-save cost

## Runtime and allocation evidence

The [benchmark guide](../../benchmarks/README.md) defines the .NET 10 runtime
and allocation workloads; the xUnit tests keep the structural and correctness
controls. Every table on this page belongs to the source revision, engine
versions and date it names and is no promise for another version or machine.

## Operation shapes and limits

A Host save with direct receipts and an exact reachability delta exercises
different code from a plain EF save or a named Graph bulk mutation. Record
these operations separately. For Host saves record the before/after capture,
the save callback, effect enumeration and cleanup. An EF interceptor does
not observe every native command. Keep database counters, EF command counts,
allocated bytes, retained records and elapsed time separate.

- The MySQL family can verify known simple directed text-key additions in
  pages of up to 256 when only the target varies and no payload is written.
  Other eligible pages verify up to 128 additions, including canonical
  endpoint spellings and selected payload. A single eligible deletion can
  read both old canonical principals together before the Host writes.
  Physical absence after deletion is verified independently.
  A single Host save may add new nodes and edges in any order in the same
  qualified instance. Graph keeps each node's individual point and lifecycle
  checks and verifies the edge subset in pages. Contiguous edges use an offset.
  Interleaved nodes require an ordinal array to preserve input order. The
  persistence callback runs once. A mismatched node or edge rejects the group.
  Unknown generated coordinates, mixed operation kinds, filtered mappings
  and unsupported adjacency shapes retain individual verification. The explicit
  `GraphDirectHostBatchTests` cover sizes 1, 50, 127, 128, 129, 255, 256, 257, 500 and 2000
  with fixed and changing sources and with and without adjacency.
- Portable Host saves can fold common locator components and verify
  multiple independent native predicates in one command. The Host still
  determines how EF writes the originals. PostgreSQL read protection
  validates the complete set of owners on each protected page.
- Named bulk input stages preserve ordinal order on both write and read.
  Native original-row batching requires independent mappings with exact
  correlation. Generated keys, selection withdrawal and direct receipts
  have separate contracts. A staging command count excludes original
  writes, validation, protection, publication and cleanup.
- [Changed origins](../decisions/D-078-operation-local-delta-frontiers.md)
  restrict positive transitive expansion. With complete comparison the two snapshot scans still
  depend on the admitted edge count. Direct neighbors can use one result
  role. SQL recursion requires a proof of complete execution. A selected
  MySQL-family closure checks the current session limit before recursion.
  For up to 128 selected seeds the first proof inspects at most 129 projected
  steps. On overflow a second bounded check can prove that the selected
  walk ends within two hops. For one bound anchor MariaDB can additionally
  prove a complete first frontier or check the reachable closure itself.
  A warning or an inconclusive proof keeps the ordered traversal. Neither
  the page size nor the recursion setting limits the correct result.
  Larger seed sets retain the complete proof.
- On a skewed directed graph the MySQL adapter can prefer the primary
  index when the scope and incident endpoint form its complete prefix.
  For an eligible fixed origin, the live walk uses the same consistent
  read as its preflight. It never uses a locking insert to publish a
  newer version of the edges. Mutation snapshots retain separate ownership.
  A single validated interval on edges can use the native walk with a
  mapped comparison parameter. The validation still reads the entire scope,
  including intervals outside the requested component. Multiple windows,
  recurrence and node restrictions retain their existing admission path.
- A plain unfiltered node population with a complete physical primary key
  can expose scoped keys directly. Seek pages can then use the native index.
  Deep offsets still visit the preceding keys. Asking for an exact count
  or a complete list still costs work proportional to the population.
  Filtered and metered requests keep their accounting and validation.
- MariaDB can return one count from an unmetered physical scope barrier.
  Without journal coverage it still locks the full range. With two indexed
  endpoint relations, two probes per common pair replace grouping the entire
  union. Only the initial capture needs a private reverse index. With two
  qualified scalar relations, MariaDB can compute both closures and store
  just the changed pairs in one shared result table. Intermediate recursive
  work can still grow with both reachable relations.
- Synchronous ordered and spatial indexes still publish complete immutable
  generations. A changed node can therefore require a full population
  read. Benchmark each index alone, both together, and no active index.
  Ordered seeks use the complete sort tuple and a unique coordinate where
  qualified. Persistent spatial searches can read up to 64 ordinal neighbors
  together. Clustered coordinates may still require visiting every node.

## Recorded qualification

Status: 2026-11-03. All 24 native and sixteen PostgreSQL 10k/100k workload
cases passed, with actual local SCIM and native plan evidence below. The six
complete MySQL/MariaDB processes retain only their [two known external transport failures](../../tests/README.md#known-external-transport-failures) each; the complete portable suite passed all 1,902 cases. These are
functional/source qualification results, not a claim of universally faster
adjacency or an application-invisible footprint. SQL Server was not part of
this run.

The 16/48-node measurements in [identity layouts](identity-layouts.md) and
[adjacency layouts](adjacency-layouts.md) come from an earlier source revision
that processed the complete population in a portable Host save. The results
here use other declared workloads, so no ratio between the pages is a speedup.

## Executed local SCIM Host-save comparison

The [public SCIM mapping](../../samples/Doka.Graph.Scim.Consumer/ScimGraphContext.cs)
is used unchanged: converted Guid directory scopes, composite resource-kind and
opaque string node identities, private node/edge/instance proofs and compact
node adjacency. Opaque identifiers preserve case and trailing spaces through
the selected native comparison. This is the published example mapping, rather
than the simplified Int64 large-workload model below.

The [footprint regression](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Consumers/ProviderScimHostSaveFootprintTests.cs)
creates two independently owned databases containing the same foreground and
either 8 or 40 additional resources/memberships in the same graph instance. Both
contexts use their actual measured native connection and mutation-qualified
Host transaction. The joint action performs:

1. One tracked membership insertion through public `SaveGraphHostChangesAsync`.
2. A save with no new tracked change.
3. Actual membership deletion/persistence followed by an injected Host callback
   failure, requiring the stored removal to roll back.

The completed November 3 local comparison observed:

| Target / unit | Background memberships | Add | No tracked change | Removal plus callback-failure rollback |
| --- | ---: | ---: | ---: | ---: |
| PostgreSQL 18, native command executions | 8 | 98 | 0 | 104 |
| PostgreSQL 18, native command executions | 40 | 98 | 0 | 104 |
| SQLite memory, native statement starts | 8 | 71 | 0 | 68 |
| SQLite memory, native statement starts | 40 | 71 | 0 | 68 |

Both footprint cases passed; the accompanying six public SCIM service scenarios
also passed on each of those two targets at this checkpoint. Those are two
local footprint cases and twelve service cases. The final complete portable
process separately passed all six footprint cases and all thirty-six public
SCIM service cases on PostgreSQL 15/16/17/18 and SQLite file/memory. The dated
native counter observations below are not inferred for another target by
changing their label.

PostgreSQL reports balanced starts/stops and zero native command failures for
these spans. The application callback failure occurs after successful native
persistence, so zero native command failures does not mean the application
operation succeeded. Its original failure object is preserved. SQLite's native
trace reports statement starts; it does not supply equivalent completion,
failure or protocol-byte counters.

For PostgreSQL 18, the two populations also produced equal measured protocol
traffic in corresponding spans: insertion wrote 23,752/read 194,463 bytes;
removal/rollback wrote 25,331/read 285,279 bytes; the no-change span reported zero.
These are connection protocol observations, not per-row payload sizes or a
portable round-trip unit. Setup, transaction begin, final verification reads and
observer ownership remain outside the measured local spans.

The assertions retain the inserted membership's generated physical identity
after failed removal, preserve the original membership and opaque subject key,
verify groups A/B/D, leave tracking empty and retain the caller's transaction.
The Host explicitly clears tracked state after the failed attempt; Graph rolls
back the database boundary rather than rewinding EF objects.

The regression's equal-work assertion is about native execution/statement starts
across these two same-instance background populations. It is hardware-independent.
Elapsed time, throughput, allocations and RAM do not decide pass/fail. Equal
command counts do not by themselves prove equal database examined rows or a
universally negligible footprint. The fixed cost of 98 PostgreSQL commands is still material
fixed cost worth including in an application's budget.

This operation does not request the complete initial/final reachability delta
used by `ScimMembershipService.ChangeAsync`. Requested global net effects retain
their own population-dependent evaluation. The zero no-change measurement is
an empty tracked save; it is not a promise that every idempotent Graph mutation
can return without database work.

## Shared 10k/100k workload definition

The [shared public workload](../../tests/Shared/GraphScalabilityWorkload.cs)
is consumed by both the
[native MySQL/MariaDB tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests/Scalability/GraphScalabilityStressTests.cs)
and [PostgreSQL tests](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests/Scalability/ProviderScalabilityTests.cs).
The two source representations are direct authoritative access and explicitly
maintained adjacency. Each runs with 10,000 and 100,000 authoritative edges.

One graph instance contains E edges and E+4 nodes. Its fixed foreground is
1->2->3. The remaining E-2 memberships point from nodes 6..E+3 to node 5,
creating a large incoming-neighbor population in that same instance. Two nodes
are isolated. This distinguishes a stable local foreground from large unrelated
same-instance population, while still forcing an actual large result query.

The declared graph is a directed multigraph with direct non-null Int64 graph,
node and edge keys and scoped physical primary keys. Its optional adjacency
contains no compact identities, private proofs, filters, converters, temporal
features or cost roles. The actual SCIM mapping above has separate evidence;
these large-layout results cannot be transferred to its initial proof/compact
bootstrap by changing the workload label.

Setup inserts only authoritative Host rows through finite server-side numeric
relations. It does not seed derived tables privately. Adjacency is populated
through actual public `Maintenance().RebuildAsync`. Seed and initial public rebuild have separately recorded structural native work. The
[shared set-population owner](../../src/Doka.EntityFrameworkCore.Graph/Adjacency/GraphAdjacencySetPopulation.cs)
is qualified only for its explicit closed layout; other admitted mappings
retain their complete reference population route.

Each workload executes these separately observed stages:

| Stage | Required behavior |
| --- | --- |
| Initial public rebuild, adjacency only | Build real derived coverage from authoritative rows under the maintenance boundary. |
| First and warm foreground reads | Forward reachability true, reverse false and an original-preserving two-edge shortest path. |
| Large native neighbor count | Exactly E-2 incoming neighbors of node 5. |
| Large native neighbor page | 50 ordered keys 6..55 and exact pre-slice total E-2. A 50-row result does not imply only 50 database rows were examined. |
| Local Graph add/read/remove | Add the independently named 1->3 shortcut, observe one hop, then remove it. |
| Coordinated Host add/update/remove | Persist an actual tracked edge, observe it, change its endpoint, observe replacement, then remove it through the public Host-save adapter. |
| Final reads/counts | Restore the initial reachability/path and exactly E authoritative edges plus E+4 nodes. |

The Host transaction uses RepeatableRead on MariaDB/MySQL and Serializable on
PostgreSQL. Public maintenance and ordinary reads retain their distinct
[isolation requirements](../guides/provider-setup.md#protected-inspection-versus-ordinary-reads).
The workload commits only after all stages and final authoritative checks.

## Native measurements and diagnostic boundaries

PostgreSQL uses the same physical connection for EF, Graph and the native probe.
Measurements include direct Graph ADO command starts/stops/failures and protocol
bytes. MariaDB/MySQL use actual same-session status deltas for Questions,
statement classes, handlers, rows and bytes. Those deltas include the ending
status probe. A client command count, native execution count, server Questions
value and SQLite statement-start count are different units.

`GRAPH_SCALABILITY_STAGE` records each completed stage and
`GRAPH_SCALABILITY` records the complete case. Failure diagnostics preserve
completed stages and the original exception; a failed case does not acquire a
successful final record. Dedicated EXPLAIN tests run separately and are not
included in the measured workload counters.

The first `cold-read` means the first workload read after model creation,
schema, seed and any rebuild. It is not a cold process, EF model, server buffer
pool or operating-system cache. Functional large workloads retain the suite's shared-engine parallelism and
isolated databases. Runtime/allocation runs use separate BDN processes rather
than interpreting concurrent xUnit process samples as Graph attribution.

Native EF query-compilation diagnostics use the fixture's existing
[NativeCommandProbe](../../tests/Shared/MySql/NativeCommandProbe.cs).
Its `Observe()` scope starts after authoritative seed, and stage records use
`QueryCompilations` deltas. A redundant singleton compilation observer was
removed after the complete MySQL 9.7 process exposed EF's service-profile limit
before workload execution. No additional native DI root or different fixture
options are needed. The portable scale fixture instead owns its compatible
native/Graph service root so its intentional engine-specific model profiles do
not accumulate in EF's automatic process-global provider cache.

Existing native command timeouts are retained. There are no CPU/wallclock,
latency, throughput, allocation or RAM pass/fail thresholds. Correct results,
identity, rollback and bounded ownership remain functional assertions.

## Intermediate large-input evidence and remaining qualification

The earlier MariaDB 12.3 100k direct/adjacency pair completed its functional
assertions, but exposed substantial native read amplification:

| Earlier 100k stage | Direct Questions / Rows_read | Adjacency Questions / Rows_read |
| --- | ---: | ---: |
| Large neighbor count | 2372 / 1,502,990 | 2374 / 80,079,266 |
| Large neighbor page with exact total | 2373 / 1,502,990 | 2375 / 80,079,266 |

These are preserved intermediate measurements, before the current native query
repair. A passing result did not establish an efficient adjacency plan. The
similar command counts hid a large difference in database row work; therefore
command-count independence alone is insufficient for large-read qualification.

An intermediate complete MariaDB 12.3 native run then reported 3,417 passed and
five failed cases: two known external transport controls and three adjacency
query timeouts, covering the diagnostic neighbor scan and 10k/100k workloads.
The scalar-only revision did not qualify: these three query failures were
Graph execution failures, not external driver failures or removed tests. They
prompted the catalog-qualified native access path described below. The corrected
four-case MariaDB workload now passes inside the completed repaired native
process, whose only failures are the two external transport controls.
The other completed provider results retain their separate actual execution
scope below; MariaDB success alone was not used to infer them.

## Corrected MariaDB 12.3 workload

All four selected direct/adjacency cases at 10,000 and 100,000 edges passed,
including exact neighbors/page totals, original-preserving paths, local Graph
writes, real Host endpoint changes and final authoritative counts. This is the
executed corrected MariaDB workload, not a result inferred for MySQL, PostgreSQL
or another complete native profile. The complete MariaDB 12.3 process has
separate executed evidence, with its two retained external transport failures.

### Qualified native access path

The [named-arc reader](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyRead.cs)
uses the [existing native index reader](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mapping/MySqlGraphNativeIndexFacts.cs)
to inspect the actual complete primary-key tuple before selecting its logical
original lookup. It verifies ordered columns, uniqueness, no prefix, BTREE,
ascending direction and native visibility against the mapped scope/generation/
logical-key/kind/orientation tuple. Qualifying this named-adjacency reader adds
one native catalog inventory. It does not require SHOW privileges or select an
index merely from a model annotation.

The selected native root uses that qualified `PRIMARY` path while retaining the
original ownership/decoder predicates and correlated scalar check. Mutation-frame
current roots keep their existing `LOCK IN SHARE MODE`; ordinary reads retain
their captured read view. A nonmatching native tuple does not receive the hint
and retains the existing qualified unhinted route. The scalar expression alone
was not an accepted performance fix; actual native access and executed work
are part of this qualification.

### Actual native work

The following structural native counters are from the completed
November 3 corrected-observer MariaDB 12.3 four-case repetition, including
configuration projection and typed parameter reuse. All four passed. The prior
complete 3,440-case native process passed 3,438 and failed only the two known
external transport controls; product assemblies are byte-identical across those
executions. The test-only observer lifetime changed. Runtime/allocation
comparisons now belong to BDN rather than those historical process samples.

Each measured cell below is **Questions / Rows_read**, including the ending
status probe. Rows_read is a server status count, not physical disk IO or a
distinct-row count. A dash means the direct layout has no derived public rebuild.
First and warm foreground reads have equal Questions/Rows_read in these records;
this is not an assertion of equal elapsed time, allocations or cache warmth.

| Edges | Layout | Initial public rebuild | First / warm foreground read | Large neighbor count | Page with exact total |
| --- | --- | ---: | ---: | ---: | ---: |
| 10,000 | Direct | - | 60 / 40,063 | 263 / 149,475 | 264 / 149,475 |
| 10,000 | Adjacency | 60 / 250,053 | 69 / 40,083 | 266 / 189,213 | 267 / 189,213 |
| 100,000 | Direct | - | 60 / 400,063 | 2,372 / 1,502,990 | 2,373 / 1,502,990 |
| 100,000 | Adjacency | 60 / 2,500,053 | 69 / 400,083 | 2,375 / 1,902,728 | 2,376 / 1,902,728 |

At 100k, the corrected adjacency count now records 1,902,728 rows versus the
preserved earlier 80,079,266-row observation for that workload. Direct count
records 1,502,990. The corrected page adds one Question to its count workload
and reports the same Rows_read in each layout. This is actual selected native
work; it does not make adjacency a universal read winner.

The first/warm foreground bundle still reads about 4E rows: 400,063 direct and
400,083 with adjacency at 100k. Public rebuild reads 2,500,053 rows at 100k despite
a fixed 60 Questions. Passing the large-neighbor case does not establish that
small pair reads or maintenance are independent of the total population.

| Edges | Layout | Local Graph add | Local Graph remove | Host add | Host endpoint update | Host remove |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 10,000 | Direct | 44 / 20,044 | 29 / 20,013 | 5 / 0 | 6 / 1 | 6 / 1 |
| 10,000 | Adjacency | 95 / 64 | 45 / 21 | 57 / 27 | 75 / 46 | 52 / 21 |
| 100,000 | Direct | 44 / 200,044 | 29 / 200,013 | 5 / 0 | 6 / 1 | 6 / 1 |
| 100,000 | Adjacency | 95 / 64 | 45 / 21 | 57 / 27 | 75 / 46 | 52 / 21 |

Maintained local-write row work is stable across these two populations, but the
fixed overhead remains visible: 95 Questions for Graph add and 57/75/52 for the
three Host stages. Direct Graph writes use fewer Questions but read about 2E
rows for their broader protection. The direct Host-save layout has no selected
proof/adjacency upkeep and forwards ordinary EF persistence. Comparing its 5/6/6
Questions to protected maintained Host work is not an equal-obligation benchmark.

### Runtime and allocation reproduction

The earlier single-pass GC/RSS observations are not retained as performance
rankings. Execute `ScalabilityBenchmarks` and `ScimBenchmarks` through BDN for
warmed, repeated complete workloads. Structural counts below remain scoped to
their recorded inputs; a correct result does not prove negligible footprint.

## Retained MariaDB branches and MySQL 9.7

All six native targets completed their full native processes, with only the two
known transport controls failing per target. MySQL 9.7 used the corrected native
compilation observer for its complete rerun; the other five completed their full
processes on the prior test assembly and then passed all twenty changed-harness
scale repetitions. Product assemblies are unchanged. The six external public
consumer processes passed 105 cases each, and actual NestedSet coexistence
passed four per target. These are distinct execution scopes; repeated scale
cases are not additional unique contract cases.

The 100k MariaDB branch comparison below uses the corrected-observer execution.
Each cell is Questions / Rows_read. A branch-specific difference of a few rows
is preserved rather than copying MariaDB 12.3 measurements to another server.

| MariaDB | Layout | Rebuild | First foreground read | Neighbor count | Page with exact total |
| --- | --- | ---: | ---: | ---: | ---: |
| 10.11 | Direct | - | 60 / 400,063 | 2,372 / 1,502,990 | 2,373 / 1,502,990 |
| 10.11 | Adjacency | 60 / 2,500,057 | 69 / 400,085 | 2,375 / 1,902,728 | 2,376 / 1,902,728 |
| 11.4 | Direct | - | 60 / 400,063 | 2,372 / 1,502,990 | 2,373 / 1,502,990 |
| 11.4 | Adjacency | 60 / 2,500,054 | 69 / 400,083 | 2,375 / 1,902,728 | 2,376 / 1,902,728 |
| 11.8 | Direct | - | 60 / 400,063 | 2,372 / 1,502,990 | 2,373 / 1,502,990 |
| 11.8 | Adjacency | 60 / 2,500,053 | 69 / 400,083 | 2,375 / 1,902,728 | 2,376 / 1,902,728 |
| 12.3 | Direct | - | 60 / 400,063 | 2,372 / 1,502,990 | 2,373 / 1,502,990 |
| 12.3 | Adjacency | 60 / 2,500,053 | 69 / 400,083 | 2,375 / 1,902,728 | 2,376 / 1,902,728 |

MySQL does not expose MariaDB's `Rows_read` status value in these records. The
following MySQL 9.7 cells are Questions / Handler_read_key /
Handler_read_next / Handler_read_rnd_next. Handler calls are different native
operations, not distinct examined rows, physical IO or a sum interchangeable
with MariaDB Rows_read. They retain the ending session-status observation.

| Edges | Layout | Rebuild | First / warm read | Neighbor count | Page with exact total |
| --- | --- | ---: | ---: | ---: | ---: |
| 10,000 | Direct | - | 60 / 121 / 40,024 / 12 | 263 / 208,942 / 19,796 / 40,008 | 264 / 208,943 / 19,845 / 40,008 |
| 10,000 | Adjacency | 66 / 200,538 / 140,374 / 74 | 69 / 309 / 127 / 27 | 266 / 248,736 / 39,693 / 40,013 | 267 / 248,737 / 39,742 / 40,013 |
| 100,000 | Direct | - | 60 / 121 / 400,024 / 12 | 2,372 / 2,101,051 / 199,093 / 400,008 | 2,373 / 2,101,052 / 215,549 / 400,008 |
| 100,000 | Adjacency | 66 / 1,900,524 / 1,200,358 / 74 | 69 / 309 / 127 / 27 | 2,375 / 2,533,641 / 431,797 / 400,013 | 2,376 / 2,533,642 / 431,846 / 400,013 |

The first/warm native operation cells are equal within each MySQL 9.7 case.
At 100k the direct foreground uses 400,024 sequential handler reads, versus 127
with adjacency. This useful native distinction does not eliminate the large
neighbor workload's population work or command batches.

| MySQL 9.7, both populations | Local Graph add / remove Questions | Host add / endpoint update / remove Questions |
| --- | ---: | ---: |
| Direct | 50 / 35 | 5 / 6 / 6 |
| Adjacency | 103 / 53 | 65 / 83 / 60 |

The existing native compilation probe reports six EF query compilations for
the 100k neighbor count and two for its exact-total page in both layouts.
These are actual observer deltas, not query execution counts or an absence of
compilation. MySQL 8.4's four changed-harness scale cases also passed; its
native full process retains only the same two transport failures. Runtime
and allocation rankings require BDN output, not shared-process samples.

## Corrected PostgreSQL 18 workload

The final complete portable process passed sixteen corresponding
direct/adjacency cases at 10k/100k edges, four on each PostgreSQL 15/16/17/18,
plus four separate native plan controls and four service-root lifetime/model
controls. The PostgreSQL 18 measurements below come from that complete
1,902-passing-case process. Every measured stage reports equal command
starts/stops and zero native failures. The source still uses its qualified Host
transaction; these measurements are not performance evidence for another
mapping or an unmeasured database engine.

| Edges | Layout | Rebuild command starts | First / warm read starts | Neighbor count starts | Page with exact total starts |
| --- | --- | ---: | ---: | ---: | ---: |
| 10,000 | Direct | - | 78 / 78 | 192 | 193 |
| 10,000 | Adjacency | 142 | 96 / 96 | 198 | 199 |
| 100,000 | Direct | - | 78 / 78 | 1,598 | 1,599 |
| 100,000 | Adjacency | 142 | 96 / 96 | 1,604 | 1,605 |

| Layout, both populations | Local Graph add / remove starts | Host add / endpoint update / remove starts |
| --- | ---: | ---: |
| Direct | 29 / 23 | 3 / 3 / 3 |
| Adjacency | 67 / 69 | 69 / 128 / 79 |

The adjacency Host update has a substantial fixed 128-command cost, although
these two populations report the same local counts. The direct Host mapping
has no selected proof/adjacency upkeep, so its three ordinary EF commands do
not represent the same obligations.

At the later post-parameter-reuse 100k checkpoint, direct count reads
12,558,537/writes 9,154,966 protocol bytes; adjacency reads
12,584,360/writes 9,501,459. Their exact-total pages read
12,560,167 and 12,585,990 bytes, respectively. These are native connection
transport measurements, not server examined-row counts; they cannot establish
population-independent database read work from stable foreground starts.

The repeated BDN scalability cases retain this actual public workload and
its native isolation/cleanup. Historical single-pass timing/GC figures are
not an authority for runtime or memory conclusions. Structural observations
above do not imply population-independent database work.

## Shared configuration, parameter and index ownership

The [configured-route projection cache](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphConnectionConfigurationCache.cs)
is shared by the MySQL/MariaDB, PostgreSQL, SQLite and SQL Server reference
providers. Weak connection keys and a weak reference to the exact immutable
configuration string avoid rooting closed connections or retaining credentials.
Only an allowlisted nonsecret projection is retained. An equal-content replacement
string is reparsed: SQLite private stores can have different reference identities.
This cache does not replace native connection/database/session authority checks.
SQLite resolves relative paths and `DataDirectory` against the current Host
environment on each capture, rather than caching their resolved location.

The [uniform-column classifier](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphUniformBatchColumn.cs)
is consumed by both the
[native typed set writer](../../src/Doka.EntityFrameworkCore.Graph.MySql/Queries/Results/MySqlGraphSetTable.cs)
and [shared relational set writer](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetTable.cs).
One typed parameter can serve an identical eligible immutable value in one
column of the current command chunk. Reuse does not cross columns or chunks,
collapse rows or change input ordinals. The closed value set and unconverted
mapping, or exact EF `EnumToNumberConverter<,>`, avoid custom equality/converter
calls. Custom, composed and subclassed converters and mutable values retain
individual cell bindings. This is parameter representation, not native key
comparison or a second bulk-mutation semantic contract.

The [common model index planner](../../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexPlanner.cs)
adds the complete logical original identity to endpoint-leading multigraph
adjacency lookup tuples only when the provider's existing native key-width
policy admits the full index. Otherwise it retains the original narrower tuple;
there is no implicit key truncation or new rejection of wide keys. Migration
metadata owns the resulting index DDL. The MySQL catalog-qualified `PRIMARY`
lookup described above separately verifies actual installed native facts before
using its hint. An intended model index is not a native execution proof.

## Provider and integration qualification

| Required scope | Status on this page |
| --- | --- |
| Corrected MariaDB 12.3 direct/adjacency 10k and 100k public workload | Executed: four passed, with the native work and remaining costs above. |
| Corrected MySQL 9.7 direct/adjacency 10k and 100k public workload | Executed: four passed inside its complete corrected-harness native process; actual handlers/commands/process costs above. |
| Corrected PostgreSQL 18 direct/adjacency 10k and 100k public workload | Executed: four PostgreSQL 18 cases plus its native plan control; sixteen large cases/four plans passed across PostgreSQL 15-18 inside complete integration. |
| Complete repaired provider/native integration | All six native profiles completed with only the two retained transport failures each; all 24 native large cases, 630 public consumer cases and 24 coexistence cases passed. Complete portable matrix passed 1,902 cases, with zero failed/unexecuted and exit zero. |

The measured primary-provider workload scope is qualified. Residual work,
optional-mapping boundaries and the absence of SQL Server measurements on this
page remain explicit. There is no claim of universally
faster adjacency or an application-invisible footprint.

## Reproduction

Use the repository's pinned .NET 10 SDK and Docker/Testcontainers configuration.
Build the actual solution before selecting cases:

```sh
dotnet build Doka.EntityFrameworkCore.Graph.slnx --configuration Release
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test --project tests/Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests --configuration Release --no-build --no-restore -- --filter-method "*GraphScalabilityStressTests.SeedAsync_LargeGraph_ReportsNativeReadLocalMutationAndHostSave"
DOKA_GRAPH_TEST_TARGET=mysql97 dotnet test --project tests/Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests --configuration Release --no-build --no-restore -- --filter-method "*GraphScalabilityStressTests.SeedAsync_LargeGraph_ReportsNativeReadLocalMutationAndHostSave"
DOKA_GRAPH_PROVIDER_TARGET=postgres18 dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests --configuration Release --no-build --no-restore -- --filter-method "*ProviderScalabilityTests.SeedAsync_LargeGraph_ReportsNativeReadLocalMutationAndHostSave"
DOKA_GRAPH_PROVIDER_TARGET=postgres18 dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Providers.Tests --configuration Release --no-build --no-restore -- --filter-class "*ProviderScimHostSaveFootprintTests"
DOKA_GRAPH_PROVIDER_TARGET=sqlite-memory dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Providers.Tests --configuration Release --no-build --no-restore -- --filter-class "*ProviderScimHostSaveFootprintTests"
```

Use separate processes for retained native target profiles. The focused selectors
reproduce these declared workloads; they do not replace the complete suites.
SQL Server remains secondary and has no native large-input result in this ARM
environment.

## Bounded static path reads

For eligible directed simple graphs, the default exact solver can read
neighboring integral keys in one range. The window holds up to 128 rows
and a boundary probe. It serves only complete incident lists. A split
list or poor locality returns control to the ordinary reader. Explicit
budgets and algorithm selections keep their own execution paths. The
solver retains its ordering, cost validation, arithmetic and tie rules.

### Journey reads

Forward journeys with direct integral endpoints, a duration read from
stored ticks and optional direct validity bounds can read the original
edges and principal existence flags in one query per expansion. Graph
limits the query to the current node. It processes an incident list only
when the entire list fits. A boundary row beyond the limit returns control
to the ordinary reader before any transition is charged. Node time roles,
recurrences, duration profiles, filters, explicit search limits and
exploration keep their original projections. The same journey solver
decides departures, waiting, arrival and tie breaking.

## Optional change journal

### Delta capture without a journal

Without a journal, a reachability delta reads the one-hop facts of the
whole selected instance before and after the change. Graph reads them with
single set-based statements if the primary keys meet these conditions:

- The node primary key lies within the mapped graph and node key.
- In a graph without parallel edges, the edge primary key equals the mapped
  graph, source and target key.
- In a multigraph, the edge primary key lies within the mapped graph and
  edge key. Parallel edges count as one endpoint pair.

Other mappings read the facts in pages of at most 128 frontier rows. Both
ways grow linearly with the unrelated edges of the instance, and the pages
need many more statements. If the group is one save, use the delta of one
save below. For other work, the journal limits the reads to the changed
sources.

On MariaDB, the closure runs as one recursive statement that lifts
`max_recursive_iterations` for itself. A session value below the server
default of 1000 keeps the iterative search, which needs several statements
per step of the walk.

### Delta of one save

If a group only saves the tracked changes of one context, call
`SaveChangesAsync` on the capture instead of `ExecuteAsync`:

```csharp
var writer = db
    .Graph<Membership>()
    .InGraph(inventory)
    .Structural()
    .Mutations();

await writer
    .WithReachabilityDelta(writer.ReachabilityDelta().Structural().IncludingCyclicSelfPairs())
    .SaveChangesAsync(
        db.SaveChangesAsync,
        async (effects, token) =>
        {
            var added = await effects.Reachability!.Added.ToListAsync(token);
            var removed = await effects.Reachability.Removed.ToListAsync(token);
        },
        cancellationToken);
```

Graph then knows every edge change. It derives the old view from the final
edges and these changes, and it walks only from the changed edges. It neither
copies nor reads the unrelated part of the graph instance. No journal and no
migration is necessary.

The delegate must not change nodes or edges in any other way, for example
with SQL from an interceptor. Use `ExecuteAsync` for such work.

The result is always exact. Graph uses the full comparison of the previous
section if one of these conditions is not met:

- The graph is directed, without a maintained adjacency, and has one node and
  one edge source with the primary keys of the previous section.
- The graph and node keys have the type `int`, `long` or `string` and no value
  converter. On MariaDB and MySQL, each of them is one column.
- The request selects no source nodes, does not include all self pairs, and
  sets no query limit.
- No table of the database has a trigger, and the foreign keys of the three
  graph tables have neither a cascade nor a set action.
- The account can prove this. MySQL needs the `TRIGGER` privilege for the
  schema and SQL Server the `VIEW DEFINITION` permission for the database,
  because both hide triggers from other accounts.
- On MariaDB and MySQL, an index of the edge table starts with the source key
  and another one with the target key, each alone or after the graph key.

### When to enable capture

Use the [transactional journal](../decisions/D-080-transactional-change-journal.md)
for frequent, local structural deltas that are not one save, when most edges
in the same graph instance are unrelated to each change. Leave it off by
default. It records
the first state of touched pairs for the current transaction. It supplies
neither an audit history nor a replacement for the application's SCIM events.

| Workload | Starting point |
| --- | --- |
| Small instance, few deltas, or mainly imports | Start without a journal. Every writer pays for the triggers. |
| Thousands of unrelated edges and frequent local changes | Compare both paths with the actual Host callback. Include direct and indirect writes. |
| 10,000 or more unrelated edges and repeated local changes | Prioritize a journal trial. In the SCIM star workload this was already beneficial for a single cycle change. |
| 100,000 to 1,000,000 unrelated edges | Prefer capture for repeated local deltas if trigger costs and lock behavior are acceptable. |
| A change reaches most of a dense graph | Measure the affected component separately. The journal cannot shrink the required result. |

These are workload examples, not automatic thresholds. The comparison used
a disconnected star and a two-node cycle in one MariaDB 12.3 instance.
For the 2,000-member case the extra trigger work can outweigh the saving
on a single bulk addition. A database with many small instances behaves
differently from one large instance. Count unrelated edges within the
selected instance, not the size of the whole database.

For a representative period measure the time saved per coordinated group
with capture, including its own trigger cost. Multiply by group frequency.
Compare that saving with extra time on **other** writers and imports over
the same period. Include lock waits and operational cost. Use the same
indexes, transaction isolation, data distribution and request mix. Separate
the cost of locating the row from saving it and reading the complete delta.
EF alone is a write baseline and does not compute reachability effects.

### Fixed cost of a small change

For a qualifying three-table group, MariaDB can read the tables, indexes,
coordinate domains and character widths in one command. With a journal,
admission already holds the metadata locks. Without a journal, an empty
locking read first resolves all three sources. The regular range locks and
the complete before/after comparison still apply. MySQL shares the catalog
batch only after successful journal admission. No observation survives the
mutation scope.

MariaDB checks the seed count before sending the walk. An unchanged topology
requires no expansion. Otherwise the walk and the final projection run in
one compound statement. Each transition checks its own diagnostics and the
last receipt counts only projected rows. MySQL keeps separate wave tables.

On MariaDB, journal entry reads the version and page size alongside transaction
activity. Compatible admission checks share a catalog read. Later transaction
and database checks stay independent. Small walks and their published deltas
share a temporary table with disjoint row tags. With more than eight physical
events and work to expand, a separate result table keeps bulk reads away
from intermediate rows. This choice never limits the number of effects.

For pure edge insertions or pure edge deletions with a common source or a
common target, MariaDB can use the graph without those edges as a baseline.
Every new positive path has a first and a last changed edge. The common
endpoint lets one changed edge connect the unchanged prefix and suffix,
even for a cycle. Graph excludes pairs already connected in the baseline.
Deletion uses the same difference with the states reversed. Other event
shapes retain the general comparison.

For eligible scalar string keys the final MariaDB command can return up to
eight reachability changes alongside its receipt. Plain reads can use those
rows directly. Filters and projections still use the native relation. An
empty direction needs no unfiltered read when the receipt proves emptiness.

For qualifying MariaDB and MySQL groups requesting both kinds of effects,
up to eight direct changes with scalar variable-length string keys can stay
in the existing operation buffer. Plain reads and counts use owned copies
or their exact length. A filter or projection still runs in SQL with the
original column mappings and creates the native relation on first use.

One verified Host batch can lend its canonical endpoint
array to the direct reader. This requires an empty direct relation, the
unmetered scalar mapping and at most 2,048 pairs containing at most 32,768
UTF-16 code units in total. Only the requested batch becomes typed changes.
An additional direct operation drains the retained pairs first, preserving
their operation index. Composition also materializes the native relation
before the first SQL read. A mixed journal result requiring both directions
on the server also keeps direct changes there for the combined reader.
A proved empty direction leaves at most one pair query for a plain read.
Larger inputs use bounded database batches.
The limits affect storage only. The callback lifetime and the full
reachability comparison remain unchanged.

For identical ASCII scope operands in a verified Host batch, the protected
non-null utf8mb4 VARCHAR mapping without conversion proves equality. Other
spellings still use the server comparison. Eligible MariaDB groups can read
stable server facts at entry and combine the next transaction activity check
with source inventory. Host children and finalization still check activity
independently.

Measure small additions and removals separately. Include the Host save,
the requested effects and workspace cleanup. A lower command count reduces
network latency but cannot eliminate the cost of checking unrelated edges
on the full comparison path.

### Deployment and permissions

Call `graph.PreferChangeJournal()` once in the
[graph mapping](../guides/migrations.md#automatic-change-journal)
and apply ordinary EF migrations. No per-context activation or manual SQL
is required for this model. Use `writer.RequiredIsolation` when opening
the host transaction. It selects RepeatableRead for MariaDB and MySQL and
Serializable on PostgreSQL, SQLite and SQL Server.
The Host owns commit and rollback.

Reserve both private tables and all nine triggers for Graph. Installation
requires table and trigger DDL privileges. The runtime must see the
complete catalog including trigger bodies and all five FK actions, read
the tables and insert and delete registrations. Trigger execution requires
access to the anchor and change rows. Maintain these rights for the definer.
Do not shadow, truncate, tamper with or bypass these objects. All writers
must keep FK and uniqueness checks enabled. Coordinate schema changes offline.

### Journal provider support

| Engine | Support and qualification boundary |
| --- | --- |
| MariaDB 10.11, 11.4, 11.8, 12.3 | Eligible mappings with ordinary EF migrations. Explicitly test the application's writer mix. |
| MySQL 8.4 and 9.7 | Ordinary EF migrations with a separate candidate table during traversal. A wave reads each temporary relation once to respect [8.4](https://dev.mysql.com/doc/refman/8.4/en/temporary-table-problems.html) and [9.7](https://dev.mysql.com/doc/refman/9.7/en/temporary-table-problems.html) restrictions. |
| PostgreSQL | The transaction-local image journal includes bulk changes and [TRUNCATE](https://www.postgresql.org/docs/current/sql-createtrigger.html) visible in the protected final state. No trigger function or role change is required. |
| SQLite | The image journal compares actual rows, including indirect deletions from [REPLACE](https://www.sqlite.org/lang_conflict.html) with recursive triggers disabled. |
| SQL Server | The same image comparison supplies changed origins to iterative expansion. No trigger or [EF OUTPUT change](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/misc) is required. Native verification requires an x64 server. |

### Transaction-local image journal

On PostgreSQL, SQLite and SQL Server, `PreferChangeJournal()` uses the
existing rollback image and protected final rows for eligible structural
deltas. Two native set differences select removed and added endpoint pairs
before walking affected origins. These statements compare the entire
selected instance. They need no extra migration objects, per-row trigger
writes, second copy in the application or change-tracker notifications.
`HasMappedChangeJournal` stays false because it reports migration ownership.

Use this option to compare native set difference with the default grouped
comparison on your actual data. The trigger-based crossover estimates
above apply only to MariaDB and MySQL. The image journal still reads both
inputs and the engine can allocate work space proportional to their size.
It cannot provide a cost bound based only on the number of changed rows.

Both endpoint joins must be valid on each side before physical keys can
participate. The walks publish the corresponding principal values. Filters,
unsupported domains, installed workspaces, explicit limits and unqualified
images retain the exact comparison path. A strict MariaDB mapping still
rejects other providers. See the [migration guide](../guides/migrations.md#automatic-change-journal)
for the typed SafeMigrations 10.8.0 integration and the raw SQL restriction.

For a simple edge with no required extra values, the typed operation takes
the existing effect consumer and returns the mutation receipt.

```csharp
var writer = db.Graph<Membership>().InGraph(inventory).Structural().Mutations();
var request = writer.ReachabilityDelta().Structural().IncludingCyclicSelfPairs();
var capture = writer.WithReachabilityDelta(request).WithDirectChanges();
var receipt = await capture.AddEdgeAsync(source, target, ConsumeAsync, cancellationToken);
```

Use `RemoveEdgeAsync` for deletion or `ExecuteAsync` for an open callback.

Inside the consumer, `var snapshot = await effects.ReadAllAsync(cancellationToken);`
materializes the requested sets in memory. The receipt and owned lists
survive the callback, including if the Host later rolls back. An omitted
set is null and a requested set without changes is empty. Eligible MariaDB
groups with separate private pair and direct tables can read added pairs,
removed pairs and direct changes in one command. Other groups read the
requested sets individually. Prefer the individual batch readers for
unbounded results or when only part of the output is needed.

Include the scope in Host lookup predicates when the business key includes
it. Graph cannot rewrite arbitrary Host queries. With the example primary
key, filtering by Group and Member alone can scan every inventory.

Admission requires an unfiltered simple directed structural graph allowing
self-edges, one instance table, one node table and one edge table with plain
scalar coordinates. The original primary keys follow the definition order.
A reverse edge index starts with scope, target and source. The original FKs must
restrict changes and match the actual parents. Cascades on originals bypass
row triggers. Additional storage roles, temporal views, source filters,
all reflexive pairs and unsupported execution budgets retain reference execution.
Missing or mismatched proofs prevent admission. Database errors still propagate.

The instance lock lasts through the Host transaction. Same-instance writers
can block or deadlock. InnoDB can also lock the gap at the end of one
instance's edge range. An insert into a different instance can wait if it
falls inside that gap, including the first insert beyond the last key.
Existing keys on either side of the insert can separate the ranges. An
instance key alone does not guarantee independent progress. Keep transactions
short. Do not remove locking reads to avoid contention, since an older
RepeatableRead snapshot can miss rows committed before admission.

The trigger combines the node or edge anchor check with the registration
lookup. It skips the event insert for unenrolled rows and uses a single-row
insert for captured changes. This removes a source of table-level
auto-increment contention. The owner index can still incur record and
gap waits. Compare both a shared instance and independent instances with
the application's actual concurrency and transaction duration. Record
commits, rollbacks, deadlocks, lock waits and tail latency separately.

The journal adds work even for unenrolled writers, including imports. Measure that cost before
deployment. A large affected component or long path can still require many
visited pairs or SQL rounds. The journal does not bound work on that component.

### Choose the Host lookup

When both endpoints are known within a graph, use the indexed scope and the
two coordinates. The database can seek the original primary key directly.

```csharp
var edge = await db.Edges.SingleAsync(
    e => e.Inventory == inventory && e.Group == group && e.Member == member,
    cancellationToken);
```

If a lookup deliberately spans inventories, adding a scope predicate would
change its meaning. For that workload consider an additional nonunique Host
index with `modelBuilder.Entity<Edge>().HasIndex(e => new { e.Group, e.Member })`.
Keep the existing uniqueness contract. In particular, `SingleAsync` still
rejects multiple matches across inventories. Account for extra space and
write maintenance before deploying the index.

### Work per mutation

MariaDB and MySQL record enrolled changes in a transactionally updated temporary
event table on the same connection. Graph owns that name until cleanup.
It checks for misrouted persistent events before releasing the registration.
MySQL uses a separate temporary candidate table for
each traversal. It checks row counts and warnings after each transition.
Do not infer MySQL latency or lock behavior from MariaDB measurements.

The MariaDB journal performs the reverse and positive walks in one compound
command after detecting a topology change. Each iteration checks its own
row count and warnings before advancing. A rejected transition aborts the
group. The command count no longer measures the number of frontier waves.
Count visited rows, temporary storage and database time as well.

For a typed local operation, Graph can reuse canonical principal rows only
when the claimed address uses those same locked principals. The original
must be the actual row found under that address or the verified insertion.
The borrower does not own the rows. A different address retains the independent
native comparisons. These proofs do not apply to arbitrary Host callbacks.

Without capture, an open callback may change any original in scope. For
qualified MySQL and MariaDB endpoint layouts, Graph retains the initial
private relation and validates the final locked originals directly. This
saves a second copy. Both sides still require complete inspection. A local
edit in a large instance can therefore cost much more than the changed rows.

On PostgreSQL and SQLite, eligible temporary workspaces use recursive
set operations for both directions of the delta. The statement starts
from changed origins and their old predecessors. It deduplicates positive
pairs separately on each side before comparing them. The number of commands
can stay constant as paths grow. The database still visits reachable pairs.
Explicit resource accounting, installed workspaces and SQL Server retain
the iterative path when the recursive proof does not apply.
