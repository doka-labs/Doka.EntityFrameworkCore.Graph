---
id: D-030
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Native structural EF reads, current-context translation and borrowed host read-view ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-030 -- Preserve ordinary EF translation and the host read view

## Context and Problem Statement

Structural graph reads must combine mapped graph populations, endpoint
resolution and traversal admission without changing the host's model,
context rental, transaction or pending tracked changes. A source predicate
can depend on current context values, native global filters, converters and
provider-specific translation. Reusing SQL text extracted from an earlier
query would not preserve that execution contract.

[D-026](D-026-typed-ef-roles-and-model-qualification.md) qualifies declarations
against the actual model. This decision realizes their native read boundary
and the read ownership described in
[D-021](D-021-structural-traversal-and-read-ownership.md). Model qualification
alone does not establish native translation, identity or a shared read view.

## Decision Drivers

- Preserve ordinary EF global filters, current tenant values and parameters.
- Resolve actual entity metadata, including named shared roots.
- Read narrow scalar components without constructing or tracking host entities.
- Share the core's execution clock, work and retained-state accounts.
- Keep required graph/node existence distinct from traversal admission.
- Retain one compatible host transaction and physical session through cleanup.
- Preserve native failures and cancellation without hidden writes or retries.

## Considered Options

- Ordinary current-context EF roots within an operation-owned session lease
- Export translated source SQL into an independent Graph command pipeline
- Materialize host entities and evaluate graph predicates in memory

## Decision Outcome

Chosen option: "Ordinary current-context EF roots within an operation-owned session lease", because
it retains EF's native shaping, filter and parameter pipeline while giving a
multi-step graph answer one explicit resource and read-view lifetime.

Use `DbContext.Set<TEntity>()` or the actual named shared-type overload
selected by `IEntityType`. Compose the mapped graph scope, `SourceFilter`
and request predicates as ordinary query expressions. Substituting expression
parameters composes expressions; it does not implement a SQL translator.
Graph must not compile predicates for client filtering, transplant
`ToQueryString` or `CreateDbCommand` text, modify internal SQL trees, replace
the native generator, or suppress EF1001 to cross that boundary.

Graph-owned SQL has a separate, narrow purpose: qualified recursive reads
and private workspace commands. Use the public relational command builder,
mapped parameter helper, current connection/context and diagnostics logger.
Pass each model value through its actual relational mapping exactly once.
Prefer EF shaping; a manual scalar reader must honor the mapping's reader
method, customization, null handling and converter-from-provider once.

### Consequences

- Good, because source and native global filters remain part of the real EF
  query rather than a second interpretation of their SQL.
- Good, because lazy session acquisition includes qualifying IO in the same
  execution budget as the traversal that requested it.
- Good, because narrow no-tracking projections preserve shadow role values
  without host entity construction, Includes or navigation loading.
- Bad, because translated shape, physical source integrity and host read-view
  prerequisites require separate native qualification.
- Bad, because retaining a context/session lease through cleanup restricts
  overlapping Graph operations on that mutable host work unit.

### Confirmation

Reproduce the recorded native profiles with
`dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release`.
The default target must be MariaDB 12.3.3. With
`DOKA_GRAPH_TEST_TARGET=all-mariadb`, run the same cases on all four pinned
targets. The graph-terminal checks require narrow reads without host
construction/materialization, the population check requires no tracked entries,
closed readers before subsequent commands, and the same open host connection
and transaction after the terminal completes.

On 2026-10-29 the native suite passed 227/227 on the default target and
908/908 in the matrix: 227 each on 10.11.19, 11.4.13, 11.8.9 and 12.3.3,
with zero failures or skips. All six projects built in Release with zero
warnings/errors. Only three native test files changed; production and EF
source stayed unchanged. Earlier EF 151/151 and core 56,589/56,589 runs remain
the retained baselines; neither was rerun in this native verification.
The literal direct graph/path and admission controls now accompany selected
recursive, temporary and installed execution profiles. Parameter-shape and
same-query captured-value controls use actual current native Int64 values.

Tested identity/filter profiles include composite scope/kind, converted
case/accent equality and stored representatives, named shared roots,
shadow/field properties, positive canonical Guid endpoints through existing
long FKs, conflicting original identity, named tenant/enabled filters and
DbSet-property source dependencies. Native InnoDB/MyISAM controls qualify
the latter dependencies. These are specific profiles, not all native
key/converter/collation or pooled-filter combinations.

Read-view controls reject autocommit/read committed, preserve one tested
repeatable view across edge replacement between completed Graph calls,
include executed own writes without flushing pending tracker changes and
reject transaction
replacement at final/zero-capacity EOF. Stale pool-rental cleanup and
transaction revalidation before duplicate classification also pass. Native
transition/state limits, exploratory unknown, physical-source continuation,
no-IO support inspection and selected workspace cancellation/fault controls
are exercised. Six structural-isolation cases per engine leave mapped time,
calendar and exception roles unread and unactivated while explicit structural
terminals return their expected results.

The completed profiles now include wide/deep three-route literal agreement,
same-context/shared-connection overlap rejection before IO and invalidation
when the driver's ChangeDatabase API changes its reported database on the
same physical session. Controlled
clocks prove elapsed accounting through qualifying IO and a closed-reader
held-batch pause. Actual physical-long joined principals reject missing,
wrong-scope and nonparticipating rows before a Guid answer/path escapes.
Five `HasEntity` cases preserve the host's independent scope/EF filter and
exclude another graph's participation predicate. One pooled-context case
spans three rentals with the same model/query shape and current tenant/flag
values. The positive two-database observer remains a separate control.

Thirteen continuation cases exercise complete native physical-key positions,
frontier Sequence ordering, the explicit arbitrary-codec OFFSET fallback and
the exact tight-cap ownership boundaries below.
Native charset/collation and installed-column drift regressions also pass
on the four versions. These results establish the defined tested profiles;
untested mappings, conversions, engine configurations and failure sequences
still need their own qualification. Isolation metadata or EXPLAIN alone
provides no general view/performance proof. This technical proposal remains
proposed pending human architecture review.

Two added view controls pause one actual running temporary/installed search
after B is in Visited with the native reader/warning boundary closed. Another
context commits replacement of A-to-B by B-to-C; the same running query then
resumes and returns false under its original host transaction. This is a
same-search result in addition to the earlier across-call control.

Seven public exploration cases now cover cancellation after closed admission
for Explore/ExploreFind/ExploreShortest, cancellation after successful
temporary CREATE or installed owner INSERT, and propagation of the same
native READ ONLY 1792 exception through Explore for both stores. They check
owned cleanup and preserve the caller token/native exception and host unit.
Five continuation cases qualify direct caps 8/9, frontier caps 17/18 and a
one-record address owner that denies replacement without losing its old
native bound. These establish the exact tested sequences and caps, not all
possible interleavings or failure modes.

## Pros and Cons of the Options

### Ordinary current-context EF roots within an operation-owned session lease

- Good, because current context filters, actual mapped components and native
  parameter processing execute through the provider that owns them.
- Good, because one lease can protect all dependent reads and later worksets.
- Bad, because unsupported expressions must remain visible translation or
  qualification failures rather than silently moving to client evaluation.

### Export translated source SQL into an independent Graph command pipeline

- Good, because complete Graph-controlled SQL can express set-oriented joins
  and recursion without intermediate client batches.
- Bad, because debug SQL and a created command do not export EF's whole
  parameter extraction, shaping and current-context execution contract.
- Bad, because internal AST/generator coupling would require a separate
  version-sensitive provider integration and compatibility proof.

### Materialize host entities and evaluate graph predicates in memory

- Good, because ordinary CLR predicate evaluation supports expressions with
  no provider translator.
- Bad, because entity construction, navigation loading and retained host
  payload violate narrow bounded graph reads.
- Bad, because client equality and admission cannot stand in for native
  identity or server-side source participation.

## More Information

`Structural()` explicitly selects stored structure and ignores temporal
availability roles. An untimed mapping can use its ordinary scope; a timed
mapping needs an explicitly permitted view. No current time is guessed.
`WithQueryOptions` resolves host defaults and hard ceilings. Descriptions
remain immutable and perform no data IO; the terminal resolves the matching
scoped native executor against the actual context rental and provider.

The core starts `GraphExecutionScope`; the native source receives that exact
scope when first needed. Session qualification, all dependent commands and
consumer pauses belong to that logical execution. Omitted optional budget
dimensions incur no separate counter or clock. Graph borrows the current
relational connection and transaction and releases only its own EF open
reference. It creates no snapshot transaction, calls no `SaveChanges`,
commits nothing and overlays no pending tracker state. Already executed
host writes remain visible according to the qualified host view.

The lease excludes another Graph operation on the same context or physical
connection until readers, workspaces and helper ownership have been released.
Validate the original context rental, connection object, logical database,
transaction and native session before dependent stages. The executed database
change check uses the driver's reported Database after ChangeDatabase;
arbitrary raw USE and disabled schema tracking remain unqualified. Session
loss invalidates the answer
and dependent worksets. This does not install a hidden lock around arbitrary
host commands. The host must preserve the agreed work unit; Graph detects
observable replacement/loss. Host execution strategies remain part of the
complete host unit, without a Graph-owned retry or last-command retry after
view loss.

Required graph, source and target existence precedes ordinary negative
traversal results. Check both required endpoints even if one fails admission.
`ContainsNodeAsync` is the separate population question and ignores traversal
predicates. Fixed logical instances and mapped instance populations retain
their different existence semantics; neither invents a runtime registry.
Lifecycle and ABA guarantees require their actual later proof consumers.

Project actual scalar/component expressions and compose canonical output
keys after materialization. Preserve the complete graph/store/definition
scope and stored canonical node representative. Native case, accent,
collation and converted equality require proof; CLR ordinal comparison is
not a database equality policy. Multi-source identity, multi-source endpoint
integrity, filtered identity and participation endpoint integrity remain
separate obligations.

For `PrincipalJoin`, retain dependent FK, actual physical principal key and
canonical node tuple separately. Resolve missing, wrong-scope and
nonparticipating principals distinctly from request admission. Do not use a
convenient inner join to erase an integrity failure or cast a physical long
key into a public Guid. `HasEntity` remains host-data projection; filters
from another Graph mapping do not become its participation predicate.

Each cursor owns bounded, closed-reader batches and returns null at EOF.
Reserve projected/helper state before materialization and use SQL `Take`
even for asynchronous enumeration. Charge candidates before request
admission can hide rejected or duplicate transitions. Native stable keyset
continuation needs qualified scalar operators or a predeclared narrow
physical-address root composed with the ordinary filtered source. The native
implementation holds a counted copy of the complete physical key; frontier
continuation also holds Current.Sequence and orders by sequence before the
key. Address query metadata is declared for consumed edge roots only, before
model finalization. Range SQL contains physical-address conditions, not an
export of source predicates. Unqualified arbitrary codecs retain the stable
OFFSET reference under the same view. No buffer of all previous keys or
per-edge endpoint query is permitted.

MariaDB 12.3.3 EXPLAIN diagnostics show full-position ranges for the tested
composite, text and native-UUID cases; binary/text-Guid and frontier positions
can remain residual filters with extra lookups. These plans contain estimates,
not measured runtime rows. Correct keyset continuation does not imply a
universal access-cost improvement; full footprint comparisons remain pending.

### Re-evaluation Triggers

- EF or Doka changes root/filter parameterization, shaping or command APIs.
- A required source cannot preserve its filters through ordinary EF composition.
- A native identity or continuation probe disagrees with the stored key domain.
- A host transaction/session mode cannot preserve the complete answer's view.
- A cancellation or cleanup probe loses the primary failure or host ownership.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recorded ordinary EF source translation and operation/session
  ownership, distinguishing the limited population test from pending native
  traversal, identity and failure-path confirmation.
- 2026-10-29: Verified the 29-case direct profile on all four pinned MariaDB
  versions, including literal reachability/path, admission, required-reference,
  parameter-shape and positive observer controls. Broader native qualification
  and later workset/test changes remain unconfirmed.
- 2026-10-29: Verified 160 native cases per engine, including the named
  identity/filter, view, budget, source-continuation and temporal structural
  profiles. Retained the explicit remaining parity/concurrency/join/projection
  and elapsed-time qualification gaps without changing this proposal's status.
- 2026-10-29: Verified 213 native cases per engine, including the previously
  open overlap/elapsed/join/projection/pooling profiles and complete native
  continuation. Recorded diagnostic plan limits; human architecture review
  and broader contract/comparison qualification remain separate.
- 2026-10-29: Verified 14 additional test-only cases per engine, bringing the
  native profile to 227/908. Same-running-search interference, public
  exploration cancellation/native failure and exact tight-position caps now
  have executed controls; earlier EF/core runs remain retained baselines.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-29: The decision-maker accepted the decision.
- 2026-11-29: Status changed from proposed to accepted.
- 2026-11-29: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: all ten test projects in default
  selection with no failures; the explicit Load, Comparison, Study and
  ContainerStartup lanes (117 native and 350 portable cases) with no failures;
  the native suite in six engine processes on MariaDB 10.11, 11.4, 11.8 and 12.3
  and MySQL 8.4 and 9.7 with no failures; all six portable targets with no
  failures; a JetBrains inspection run with no findings; and a package audit
  with no known vulnerable packages. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.

### Implementation References

- [Structural scope](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Structural.cs),
  [terminal binding](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphExecutionBinding.cs)
  and [common qualification](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQueryQualification.cs).
- [Actual EF roots](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphSourceQuery.cs),
  [lazy native source](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphReadSource.cs)
  and [bounded cursor](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphEdgeCursor.cs).
- [Session](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphSession.cs),
  [host read lease](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphReadScope.cs),
  [mapped command parameters](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommand.cs)
  and [mapped scalar reader](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphValueReader.cs).
- [Native direct cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphDirectReadTests.cs)
  and [admission/observer cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs)
  supply the direct and captured-value evidence above.
- [Identity cases](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeIdentityTests.cs),
  [global filters](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphGlobalFilterTests.cs),
  [read views](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphReadScopeTests.cs),
  [session controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphSessionCleanupTests.cs),
  [budgets](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeBudgetTests.cs)
  and [temporal structural isolation](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTemporalStructuralIsolationTests.cs)
  establish the specific profiles above.
- [Joined/projection/pooled-rental controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeQualificationGapTests.cs),
  [native address query](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphAddressQuery.cs)
  and [continuation/order/plan controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeContinuationTests.cs)
  cover the added profiles; their evidence does not extend to untested combinations.
- [D-031](D-031-typed-worksets-and-session-lifetimes.md) specifies dependent
  workspace ownership; [D-032](D-032-native-reachability-path-qualification.md)
  specifies complete-operation route qualification.

### Sources

- [Microsoft global query filters](https://learn.microsoft.com/en-us/ef/core/querying/filters) (primary source; retrieved 2026-10-29)
- [EF Core 10.0.14 query execution](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Query/Internal/QueryCompiler.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10.0.14 mapped parameter helper](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Storage/RelationalCommandBuilderExtensions.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10.0.14 mapped scalar read and parameter conversion](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Storage/RelationalTypeMapping.cs) (primary source; retrieved 2026-10-29)
- [Microsoft projection and buffering guidance](https://learn.microsoft.com/en-us/ef/core/performance/efficient-querying) (primary source; retrieved 2026-10-29)
