# Complete native and compact identity comparisons

## Runtime and allocation evidence

The [BDN measurement contract](../../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)
defines separate .NET 10 runtime/allocation workloads. Build/discovery, Dry
execution and repeated measurements are separate evidence gates; see the
[current repair status](../review-remediation.md#review-04-follow-up). xUnit retains structural and
correctness controls. Historical tables retain their source scope; superseded
one-shot timing/GC samples do not justify a performance ranking or decision.

These comparisons retain complete native identity, original-edge ownership and
the existing Graph mutation boundary. They compare public operations with their
configured representation/protection obligations; an unselected direct Host save
can forward ordinary EF persistence while maintained storage adds upkeep. Measurements are diagnostic;
there are no hardware- or load-dependent pass/fail thresholds.
[D-060](../decisions/D-060-complete-native-and-compact-identity-comparisons.md)
records the representation, qualification and responsibility boundaries.

## Measurement scope: pre-remediation baseline

**PRE-REMEDIATION BASELINE:** Every measured table and run count on this page
records the step-7 source before the November 3 incremental Host-save and native
query repair. The 48-node PostgreSQL values 6,782 and 14,625 are preserved
observations of that older full-population path; they are not current repaired
Host-save costs. The same scope applies to the native/SQLite allocations,
read/write/rebuild and transport tables below.

Current source classes remain the reproduction entry points, but running changed
source does not recreate these historical tables. The
[scalability and SCIM workload page](scalability.md) separates the executed local
SCIM comparison and corrected selected MariaDB 10k/100k result from remaining
provider/full-suite qualification. Neither a small
workload nor a previously passing large input establishes general profiling
invisibility or a universal layout winner.

## Broad node and original keys without narrow Host locators

The [wide physical-key workloads](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.Wide.cs)
map node and independently named original primary keys as `(GraphId, Id)`. The
local `Id` is a converted Unicode string with a column maximum of 160 and
`utf8mb4_unicode_ci` collation. There is no numeric node or original locator to
reuse. This differs from the earlier converted-key workload, which deliberately
retains numeric physical locators.

The five layouts are direct authoritative access, native adjacency, compact
nodes, compact originals and both compact roles. Tests assert the actual private
table roles after model finalization. Requesting compact nodes must now produce
the node map; requesting compact originals must produce the original map. A
configuration flag alone is not evidence of a different physical representation.

The fixed 16- and 48-node chains use independently named full original keys.
Every layout executes the same public forward/reverse pair queries, shortest
path, local shortcut creation/removal, real coordinated EF insertion/deletion
and final reads. Adjacency layouts explicitly build and rebuild with retained
generations. Path assertions compare all original-edge keys, not only Boolean
reachability or hop counts.

Separate adversarial cases remove and reintroduce a node, remove one parallel
original while retaining the other, and roll the Host transaction back. Fresh
contexts then verify the original graph and absence of the rolled-back node.
Another case uses colliding local node/original keys in two instances and
native case/accent/trailing-space aliases. Removing an original in one instance
must leave the other instance's oppositely oriented original and witness intact.

`WIDE_IDENTITY_COMPARISON` records schema setup, every operation stage, actual
commands and parameters, same-session native counters, allocation observations,
all actual tables and exact row counts, native reported data/index bytes,
complete index columns/prefixes and a productive original/arc access plan.
Its functional report retains structural counters and native table/index facts.
The dedicated BDN identity cases own repeated runtime and allocation
observations, without an xUnit process-memory sampler.

## Canonical undirected originals and directed pair guards

The [canonical signature workloads](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.Canonical.cs)
compare two actual mapped representations for the same simple undirected graph:

- A native original signature uses full generated `Low`/`High` endpoint columns
  and a unique `(GraphId, Low, High)` index. Native `LEAST`/`GREATEST` and the
  declared native collation choose and compare the complete endpoints.
- Maintained adjacency uses its existing scoped directed pair guard and both
  original orientations. An undirected self edge has only one persisted arc.

The existing Graph writer protection remains active in both layouts. The
canonical signature does not promise narrower Graph locking or replace the
Host transaction protocol. Its additional native constraint independently
rejects a reversed ordinary EF original, including native Unicode aliases.
There is no client-side ordinal sorting, truncated key or hash identity.

The [composite endpoint cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.CanonicalComposite.cs)
also preserve a separate family component. Their generated signature orders
the entire `(Kind, Name)` tuple lexicographically using native comparison;
sorting each component independently would destroy its family/name association.
Equal native names in different families remain different nodes. Both original
orientations, a second same-family relationship and an alias self edge retain
independent correct behavior. The maintained layout must contain five arcs for
two ordinary undirected originals plus one self edge.

The [concurrent public-writer cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphAdjacencyComparisonTests.CanonicalConcurrency.cs)
start a reversed Graph insertion on another context while the first Host
transaction remains open. An independent native session must observe an actual
wait edge. After predecessor commit the contender must report already present;
after predecessor rollback it must create the sole original itself. Both paths
join and clean up the real pending writer before fixture disposal. The watchdog
bounds a broken test schedule; it is not a latency assertion.

A native unique constraint applies to its actual physical original table. It
does not prove uniqueness across separate physical original tables. Graphs
whose logical simple relationship spans such populations still require a
qualified shared guard; this table-local representation cannot silently be
selected as a substitute. Likewise, these fixtures do not establish a generic
canonical comparison capability for arbitrary native types or providers.

`CANONICAL_SIGNATURE_COMPARISON` emits stage, table and index observations.
`CANONICAL_WRITER_COMPARISON` emits the actual native wait and both logical
outcomes. Those observations identify the costs of Host generated columns and
their unique index versus headers, retained generations and reciprocal arcs.

## Responsibilities and change consequences

Canonical identity and orientation remain owned by the existing Graph mapping
and writer rules. The Host owns its optional generated signature columns and
native unique index. Native comparison remains authoritative. Compact identity
allocation, lookup, reference decoding and lifecycle are owned by the existing
adjacency implementation; tests do not add a second allocator or repair missing
maps during reads.

Changing the native key converter or collation requires checking original
constraints, generated tuple ordering, compact map uniqueness, arc endpoints,
read/output joins and migration metadata together. Changing one component must
not lead to independently maintained CLR and database identity definitions.
Adding a family component requires preserving the full tuple in the signature,
maps, witnesses and concurrent writer assertions.

## Other native provider workloads

The [portable native comparison](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderContract/ProviderAdjacencyComparisonTests.cs)
executes the same five physical representations on the selected PostgreSQL,
SQLite and explicitly selected SQL Server targets. It uses fixed-instance
graphs with complete physical node and original key columns whose declared maximum
is 136 characters, independent of the MySQL test model. Each 16- or 48-node case includes forward/reverse pair
queries, original-preserving shortest path, a complete reached-set count,
Graph and coordinated Host shortcut writes, retained rebuild and cleanup.

`PROVIDER_ADJACENCY_COMPARISON` identifies the actual native version, EF-observed setup and
operation commands/parameters/SQL volume, every mapped original/derived table
with exact rows, native index definitions and allocation observations. PostgreSQL
also reports native per-table/index allocation; SQLite reports total database
pages and freelist bytes, including every original and derived object. Missing
per-object byte values are not interpreted as zero. Runtime and allocation measurement uses the dedicated BDN cases. SQL Server execution retains the separately documented native x64
qualification prerequisite; these cases do not establish execution on ARM.

The native canonical-signature comparison above remains explicitly MySQL/MariaDB
specific. Portable adjacency parity does not qualify MySQL generated expressions
or collation rules on a different native provider.

## Executed MariaDB result

Scope: **PRE-REMEDIATION BASELINE**, before the November 3 incremental and query repairs.

The recorded pre-remediation matrix passed all 53 native comparison cases on each selected MariaDB 12.3.3, 11.8.9,
11.4.13 and 10.11.19, and MySQL 8.4.13 and 9.7.4 target. That MariaDB 12.3 full
run had 3,384 passed and [two known transport failures](../testing.md#known-external-transport-failures) outside this class; it
is not a wholly green suite. The five other native comparison selections retain
their own wider-slice outcomes. These results qualify the selected workload and
its functional controls, not every feature on every engine. The table below
uses the actual MariaDB 12.3.3 run and reports functional/schema counts.

The broad physical keys contain 128 characters / 130 UTF-8 bytes. The following
48-node/47-original chain results include every original and derived table,
index, retained generation and actual public operation. A warm read executes
forward/reverse reachability and an original-preserving shortest path.

| Layout | Schema commands | Warm read | Graph add/remove | Host insert/delete | Initial build / retained rebuild | Tables / indexes | Rows |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Direct | 5 | 736 | 43 / 28 | 1 / 1 | - / - | 3 / 5 | 96 |
| Native adjacency | 15 | 742 | 98 / 50 | 57 / 53 | 309 / 556 | 7 / 17 | 287 |
| Compact nodes | 20 | 742 | 103 / 50 | 62 / 53 | 700 / 1336 | 8 / 23 | 383 |
| Compact originals | 19 | 742 | 104 / 56 | 63 / 59 | 503 / 942 | 8 / 21 | 381 |
| Both compact roles | 24 | 742 | 109 / 56 | 68 / 59 | 894 / 1722 | 9 / 27 | 477 |
A dash means that direct access requires no derived build. The index count
counts distinct indexes, not one item per indexed column. These functional
counts do not quantify native allocation, live payload or buffer-pool residency.

After the retained rebuild, compact-node storage has 96 actual map rows and
compact-original storage has 94. Both are additional to the 96 authoritative
Host rows, 94 arcs, 94 multiedge-owner rows, one scope and two generation rows.
Complete canonical and physical witnesses, native equality indexes and foreign
keys remain included. A narrower internal identifier does not remove those
qualified ownership requirements.

The direct 48-node warm read uses 3,199 parameters and 320,786 SQL characters;
native adjacency uses 4,261 and 421,777; both compact roles use 5,209 and 519,865.
All warm reads report zero query compilations. On these chains, the complete
compact paths add mapping, lookup and maintenance work without a command-count
or total-storage reduction. These observations support workload-dependent
explicit selection. They do not select a universal production winner.

The four scalar canonical/pair cases, four composite-family/orientation cases
and independent native EF duplicate control all pass. Nonself canonical creation
uses 49 commands, three tables and four stored rows; the maintained pair guard
uses 110 creation commands plus 57 initial-build commands, six tables and eight
rows. Self creation uses 48 versus 108 commands and four versus seven rows;
the maintained representation stores one self arc.

All four actual competing reverse-writer schedules pass. Both representations
wait on the mapped instance's primary row. The native unique signature therefore
does not establish narrower Graph writer locking in this test. The separate
unrelated-original payload schedule observes a native wait for direct access
and no wait for the four adjacency layouts. That is a concrete native schedule,
with no general conflict-free or latency guarantee.

The native IO, exact rows, full index inventory and actual lifecycle outcomes
remain structural evidence for this bounded comparison. They do not establish
an allocation ranking; use isolated BDN identity cases for that question.

## Executed portable result and observation limits

Scope: **PRE-REMEDIATION BASELINE**, including the full-population Host-save path later identified as R-29.

The recorded pre-remediation full portable run passed 1,710/1,710 cases with no skips. Within it,
`ProviderAdjacencyComparisonTests` passed 72/72: ten matched 16/48-node workloads
and two repeated simple/named online/write-paused lifecycle cases on each of
PostgreSQL 15, 16, 17 and 18, SQLite file and SQLite memory. Sixty workload records
include actual shared-connection native schema/seed and every operation stage.
The native PostgreSQL versions are 15.19, 16.15, 17.11 and 18.6; SQLite is 3.53.3.
The PostgreSQL inventory uses actual relational metadata and the resolved native
schema (`public` here). No SQL Server native execution is inferred.

The following 48-node/47-original **EF-observed** command counts match across all
six targets. EF interception excludes raw native commands from Graph's session
and workspace helpers. Those additional operations were independently
observed in that baseline by the connection-owned native probe, shown separately below.
Each portable warm read also counts the reached set; it is not the same bundle
as the three MariaDB read operations.

| Layout | Warm read | Graph add/remove | Host add/remove | Initial build / retained rebuild | Exact rows |
| --- | ---: | ---: | ---: | ---: | ---: |
| Direct | 481 | 4 / 1 | 1 / 1 | - / - | 95 |
| Native adjacency | 485 | 16 / 17 | 2256 / 2249 | 1473 / 2747 | 286 |
| Compact nodes | 485 | 18 / 19 | 3405 / 3396 | 2139 / 4078 | 382 |
| Compact originals | 485 | 18 / 19 | 3590 / 3581 | 2180 / 4160 | 380 |
| Both compact roles | 485 | 20 / 21 | 4929 / 4918 | 2940 / 5679 | 476 |

### Native ADO activity including direct Graph commands

The same actual native connection is shared by EF, Graph and the existing test
probe. PostgreSQL counters observe native command executions, including direct
ADO calls, balanced completion and zero failures. SQLite counters observe native
statement starts and classify DDL, DML, reads and cleanup. SQLite can emit
multiple statements or native execution details for one client command. These
are different granularities, not portable round-trip units. Schema/seed spans
are separate; connection startup, the outer transaction begin/commit and final
footprint queries are outside individual operation spans.

PostgreSQL 15-18 native command-execution counts match on these 48-node cases:

| Layout | Schema / seed | Warm read | Graph add/remove | Host add/remove | Initial build / retained rebuild |
| --- | ---: | ---: | ---: | ---: | ---: |
| Direct | 6 / 95 | 923 | 26 / 20 | 3 / 3 | - / - |
| Native adjacency | 18 / 95 | 947 | 63 / 65 | 6782 / 6766 | 4322 / 8267 |
| Compact nodes | 21 / 95 | 951 | 71 / 73 | 10284 / 10262 | 6283 / 12315 |
| Compact originals | 22 / 95 | 951 | 71 / 75 | 10553 / 10534 | 6267 / 12279 |
| Both compact roles | 25 / 95 | 955 | 79 / 83 | 14625 / 14600 | 8510 / 16891 |

SQLite file and memory native statement-start counts also match:

| Layout | Schema / seed | Warm read | Graph add/remove | Host add/remove | Initial build / retained rebuild |
| --- | ---: | ---: | ---: | ---: | ---: |
| Direct | 7 / 95 | 915 | 20 / 15 | 3 / 3 | - / - |
| Native adjacency | 18 / 95 | 955 | 48 / 47 | 3987 / 3975 | 2530 / 4884 |
| Compact nodes | 20 / 95 | 963 | 54 / 53 | 6291 / 6275 | 3821 / 7600 |
| Compact originals | 21 / 95 | 963 | 55 / 54 | 6328 / 6313 | 3763 / 7434 |
| Both compact roles | 23 / 95 | 971 | 61 / 60 | 9012 / 8993 | 5242 / 10526 |

The PostgreSQL 18.6 protocol-byte observations below cover the actual operation
spans. They include native protocol traffic rather than only SQL text, and are
neither round-trip counts nor bytes attributable solely to Graph. SQLite offers
statement counters here, without equivalent protocol-byte observations.

| Layout | Warm read written/read bytes | Host add written/read bytes | Retained rebuild written/read bytes |
| --- | ---: | ---: | ---: |
| Direct | 587190 / 178686 | 687 / 107 | - |
| Native adjacency | 719776 / 282338 | 2592386 / 6177666 | 3158890 / 6423141 |
| Compact nodes | 766144 / 293718 | 3532672 / 9789558 | 4250490 / 10096365 |
| Compact originals | 771800 / 298166 | 3842777 / 10345548 | 4492675 / 10586335 |
| Both compact roles | 818168 / 309546 | 4939813 / 14651744 | 5739375 / 14950439 |

In this baseline, all five layouts called the same public
`SaveGraphHostChangesAsync` with the actual EF save and same native transaction.
Direct access without mapped proofs or adjacency forwarded ordinary EF
persistence. Maintained adjacency selected protected preparation, persistence
and derived publication, including complete retained-population validation
before local changes. A broad transition reused that prepared population rather
than running the same scan twice. Its then-current success, invalid-before and
callback-failure controls passed; that did not establish acceptable scaling.

The earlier duplicate-scan correction reduced EF-observed Host-add commands
from 3,203 to 2,256 for native adjacency and from 7,057 to 4,929 for both compact
roles. The resulting **pre-remediation** PostgreSQL costs were still 6,782 to
14,625 native executions, versus three for the forwarded direct save; SQLite
recorded 3,987 to 9,012 statement starts, versus three. Those are the older
configured full-protection/maintenance costs, not an isolated arc insertion or
an equal-protection microbenchmark.

The subsequent incremental repair replaces unconditional local population work
with affected-point/incident processing under the common Host transition owner.
The executed [actual SCIM local-save comparison](scalability.md#executed-local-scim-host-save-comparison)
uses another declared mapping and population shape, so its values cannot be
turned into a 6,782-to98 before/after ratio. The corrected selected MariaDB workload and still-pending remaining-provider/
full-suite qualification are recorded separately there. The smaller Graph-local add
count must not hide Host-save/rebuild costs; zero EF-observed locking commands
cannot establish absence of native protection or locks.

| Layout | PostgreSQL tables / indexes | SQLite tables / indexes |
| --- | ---: | ---: |
| Direct | 2 / 4 | 2 / 4 |
| Native adjacency | 6 / 18 | 6 / 17 |
| Compact nodes | 7 / 22 | 7 / 20 |
| Compact originals | 7 / 22 | 7 / 20 |
| Both compact roles | 8 / 26 | 8 / 23 |

SQLite file and memory schema observations match. Physical page allocation and
whole-database size have different native meanings and are not compared here.
The portable fixed-instance model has two authoritative tables and 95 rows versus three and 96 for the
MariaDB mapped-instance model. Both retain two generations and actual complete
96-node/94-original map witnesses when the compact roles are selected.

## Shared-owner change demonstration

Consider adding a `Kind` component before a native `Name` key. The existing
composite canonical test makes this concrete: `(Kind, Name)` remains one ordered
identity; equal names in different families remain distinct, including reversed
originals and a native alias self edge. This is executed behavior, not a promise
that adding a component requires no migration.

| Responsibility | Existing owner | Consequence of this mapping change |
| --- | --- | --- |
| Declare the complete key, endpoints and EF converter/collation | Host mapping and the common Graph model compiler | Add the component once to the mapped identity; native equality remains authoritative. |
| Bind private tables, columns, complete uniqueness and indexes | `GraphAdjacencyModelConvention` and the selected provider model policy | Derive private witnesses from the same bindings; migrate the changed physical schema. |
| Resolve/withdraw compact identities and decode arc references | Existing compact-reference and adjacency read owners | Consume the complete bound tuple; retain current-generation missing-map rejection. |
| Coordinate Graph writes, actual Host saves and retained rebuilds | Existing adjacency state, Host-save and maintenance owners | Consume the same bound shape; protect the before/after transition and rebuild compatible generations explicitly. |
| Optional canonical native unique signature | Host generated columns/index | Order the complete tuple; it remains table-local and cannot replace a cross-table shared guard. |

The native `MySqlGraphAdjacencyModelPolicy` copies source column facets instead
of defining a second converter/collation policy. `MySqlGraphCompactReferences`
correlates the complete scoped canonical identity and physical witness; reads
cannot allocate missing mappings. `MySqlGraphAdjacencyShape` shares one immutable
model-owned document across read/write consumers. The portable shared adjacency
owners serve PostgreSQL, SQLite and SQL Server; native SQL/facets stay in their
provider boundary. No parallel semantic engine is added for the comparison.
The actual wide-key alias/scope, parallel-original, reintroduction and rollback
cases exercise those shared bindings. The repeated simple/named online lifecycle
cases additionally verify that terminal ownership, including revision, retires
before a new target generation is allocated.

## Selection consequence

Keep direct authoritative access as the normal reference and make maintained
adjacency and additional compact roles explicit. Reuse suitable narrow Host
locators rather than create redundant maps. These bounded reads show no
command-count advantage for adjacency or compaction; map rows, indexes, writer
qualification and rebuild costs remain real. The observed native unrelated-row
lock difference can justify considering adjacency for a concrete concurrent
workload, but does not establish universal lower latency or throughput.

Canonical native signatures are a qualified table-local schema candidate. They
preserve Graph's writer contract and do not become a general automatic default.
No CPU, elapsed-time, allocation or RAM threshold gates these comparisons.
Isolated Graph peak search-state memory, native buffer-pool residency and larger
saturation workloads remain unmeasured by this program. The process samples
and page metadata must not be relabeled as those measurements.

## Execution and evidence boundary

Build the actual .NET 10 solution, then select the comparison class using the
existing native test target selector. MariaDB 12.3 is the default. Select one
engine per process when running the complete native comparison suite, preserving
the test fixture's database isolation and normal global EF provider-cache limit.

```sh
dotnet build Doka.EntityFrameworkCore.Graph.slnx -c Release --no-restore
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet \
  artifacts/bin/Doka.EntityFrameworkCore.Graph.MySql.Tests/release/Doka.EntityFrameworkCore.Graph.MySql.Tests.dll \
  -noLogo -noColor -reporter verbose \
  -class Doka.EntityFrameworkCore.Graph.MySql.Tests.GraphAdjacencyComparisonTests
```

Source availability is distinct from executed native qualification. Current
executed outcomes belong in the [qualification ledger](../coverage.md), with
actual binaries, selected engines, case counts and failures retained. These
workloads do not establish universal layout superiority, isolated Graph peak
memory, server buffer-pool residency, saturation behavior or cross-provider
canonical-signature qualification merely by compiling.
