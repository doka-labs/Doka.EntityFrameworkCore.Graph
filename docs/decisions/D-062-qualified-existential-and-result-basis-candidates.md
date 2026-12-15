---
id: D-062
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Qualified existential reachability and composed native result-basis candidates"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-062 -- Retain exact references and qualify complete native set candidates

## Context and Problem Statement

V16 compares an origin-preserving pair relation with shared reverse existential evaluation.
V17 compares repeated final query evaluation for count and page with an operation-local final
result basis. The existing reached relation already shares discovery between count and page;
that is the V17 reference, not a materialized final Host join/filter/projection.

These candidates cannot silently change pair provenance, source/target correlation, directness,
self exclusion, native comparison or the logical operation's read view and resource budgets.
An optimization over one result shape does not qualify arbitrary joins or expressions.

## Decision Drivers

- Preserve complete public semantics and actual provider-native equality and ordering.
- Keep common query rules in one owner with narrowly supplied native workspace operations.
- Consume candidates through actual request-bound execution rather than global test switches.
- Keep normal execution free of candidate-only state and telemetry or benchmark collectors.
- Compare native setup, copies, scans, writes, storage, cleanup and recovery alongside result parity.

## Considered Options

- Replace the reference with unrestricted implicit query rewrites
- Retain exact references and qualify narrowly consumed native candidates
- Materialize complete results in CLR collections and use CLR paging and equality

## Decision Outcome

Chosen option: "Retain exact references and qualify narrowly consumed native candidates", because
this preserves the agreed behavior while exposing actual alternate execution and its total cost.
Internal immutable algorithm choices travel with the effective request. V17 retains direct evaluation,
shared scan and a separately qualified shared ordered-index variant. Defaults retain references;
this decision makes no universal performance claim and adds no public strategy configuration.

### Consequences

- Good, because both candidates reuse real public terminals, original native sources and the existing failure scope.
- Good, because unsupported combinations keep the exact reference with their original complete behavior.
- Bad, because qualification boundaries and both native paths require explicit regression evidence.
- Bad, because final-basis creation adds temporary storage and commands that may outweigh repeated evaluation.

### Confirmation

The linked native candidate tests exercise both strategies on the same fixed inputs. Required outcomes
include complete origin/target/self semantics, observed-directness fallback, traversal versus output
conditions, three-target convergence, complete full-pair output, composed Host joins and scalar output,
nullable order, forward/backward positions, constant projections and exact totals on empty pages.
A multi-context control establishes the Host RR view, commits a source-row update elsewhere and requires
the complete composed scalar basis to preserve the earlier Host value.
The larger-than-one-copy-batch controls require volatile output/filter/order and expanded Host filters
to retain the direct reference. Numeric CLR keys stored as TEXT retain their actual NOCASE/C native order.
Non-involutive Host converters retain single-read output values without provider re-encoding. Independent
native read, reader-disposal and command-disposal failures must all remain visible in original order.
Actual VIRTUAL Host columns retain the reference; materialized STORED columns qualify on the same
larger-than-one-batch input, including MariaDB nondeterministic VIRTUAL values.
Public off-page division and native wide-decimal controls preserve successful direct page behavior.
Matched scan/index controls require identical complete pages, totals, empty pages and forward/backward
seek results; native ownership evidence records whether the actual index creation path executed.
Native failure controls require stored-copy budget exhaustion to release ownership and unchanged Host
transactions to remain usable; changing the Host transaction must reject reads and report incomplete
cleanup rather than dropping an object through another session. Execution evidence is recorded separately;
source inclusion alone does not establish that any target passed.

The recorded 2026-11-03 local snapshot passed all 31 joint-provider set-candidate cases on each
MariaDB 10.11/11.4/11.8/12.3 and MySQL 8.4/9.7 profile, plus 15 set/converter cases on each SQLite
memory/file and PostgreSQL 15/16/17/18 profile: 276 cases in this scope. The current complete portable
primary run passed 1,710 cases without failures or skips. This includes actual shared/indexed execution,
nullable CASE positions, retained-reference counterexamples and cleanup failures. The full MariaDB 12.3
run retains [two known external transport controls](../../tests/README.md#known-external-transport-failures); no SQL Server native execution is claimed. These
bounded observations do not change the normal reference selection.

## Pros and Cons of the Options

### Replace the reference with unrestricted implicit query rewrites

- Good, because every compatible request could automatically consume a faster qualified path.
- Bad, because an unproved rewrite can erase target provenance or native comparison and silently change results.

### Retain exact references and qualify narrowly consumed native candidates

- Good, because each candidate has a concrete consumer, a retained independent reference and a bounded proof.
- Bad, because result parity alone cannot establish a beneficial overall footprint or maintenance result.

### Materialize complete results in CLR collections and use CLR paging and equality

- Good, because an owned CLR collection could be reused for counting and slicing without native workspace DDL.
- Bad, because complete client retention and CLR equality/order do not preserve the accepted native result contract.

## More Information

### Common reverse existential evaluation

A `ConnectionsFrom` source can reverse its selected targets when all retained inner output predicates
observe only `Target` and the final existence correlation observes only `Source`. The original origin
population predicate is applied to reached origins. Target output predicates select reverse anchors;
they never exclude otherwise permitted intermediate traversal nodes. Original traversal/data predicates,
instance identity, structural/AsOf view and effective budgets are preserved.

The native worksets retain at most two distinct target origins per complete node identity. One arbitrary
representative would be wrong: an observed node may equal that representative and still reach a different
target. Two distinct representatives suffice because at most one can equal any observed node. Retaining
and propagating the first two reaches also preserves existence downstream: once two reach a node, at
least one differs from every subsequent node; a later third origin is unnecessary for this question.
The graph is read in the same qualified view and traversal admission is origin-independent.

Per-origin self exclusion remains before the final node union. Both representatives use complete copied
native coordinate equality. The capped discovery query joins the known role once, groups native O/K tuples
and admits only the remaining origin capacity. This avoids reopening one MySQL temporary role through
separate exclusion/count subqueries. No per-Host-row graph query is issued.

Any predicate observing `IsDirect`, the full pair, target information in the outer correlation, or a mixed
source/target output condition retains pair production. Projections, arbitrary joins and ordering that
lack a carried proof also retain the reference. Complete pair terminals never consume the capped relation.

### Composed native result basis

A qualified scalar final projection and its complete hidden native order/identity coordinates are
prepared through the existing exact EF scalar shaper capture. The immutable compiler layout records
physical SQL aliases, native mappings and logical-to-physical ordinals. Finalized top-level cells can
be unnamed; explicit collision-safe aliases are assigned through EF ProjectionExpression and
SelectExpression.Update without changing physical expressions or ordinals. It captures no context or request.
Native parameters retain their original provider types and facets. No SQL text parser reconstructs a shaper.
Two zero-row native schema observations compare actual source/copy types, widths and precision before
insertion. A native CTAS conversion such as VARCHAR to CHAR declines this candidate and cleans its empty
owned table before the direct reference executes. This requires ordinary SELECT access, not SHOW rights.

An empty native projection copies the temporary schema. On platforms where INSERT SELECT respects the
qualified view, insertion then evaluates every original physical projection once. Logical duplicate
cells read the same stored value. InnoDB can give INSERT SELECT a stronger/current source read under RR;
therefore the joint provider copies directly only from its actual owned private roots. Final Host joins
are read in bounded, uniquely ordered ordinary SELECT pages, closed before prepared INSERT VALUES into
the private basis. This path is restricted by the actual translated SelectExpression, including expanded
EF filters, to a proved repeatable scalar/operator/function shape. Unknown or volatile native functions
retain the reference. This adds no caller stability obligation for output expressions and uses no SQL
text parser. For repeated Host copies the joint provider additionally checks the actual native
column inventory: views, VIRTUAL columns and unknown generated carriers retain the reference;
ordinary materialized columns and STORED/PERSISTENT generated values can qualify. A ColumnExpression
alone cannot prove repeatability because MariaDB permits nondeterministic nonindexed VIRTUAL columns.
This adds an operation-local bounded information-schema read without SHOW rights or session changes.
Source evaluation can repeat across OFFSET pages; it is not described as one evaluation.
Model buffers, native parameter transport and DB rows are independently accounted. Converters, custom
snapshot transformations and unproved reader domains retain the reference rather than assuming that
FromProvider/ToProvider is reversible or idempotent.
This costs additional network traffic and commands, without changing Host isolation or session settings. Count and offset/seek page commands
consume this complete composed basis, including final Host joins and output filters. Count is computed
before any page boundary, even when the requested page is empty. Native typed getters
reuse `GraphRelationalMappedReader`. Page positions retain the same model/provider conversion as the reference.

Every stored row is retained alongside the original source relation under the same operation budget.
Copy bounds use the remaining retained budget plus one detection row where representable. Result rows,
position keys and the basis are released through the existing terminal cleanup lifetime. Original Host
connection and transaction identities are captured and rechecked. Unknown creation or failed cleanup
requires Host abort and session discard; returning from an operation does not commit its Host transaction.

MariaDB/MySQL and PostgreSQL copy native expression column semantics. SQLite CTAS assigns BINARY collation,
so its candidate qualifies only actual numeric provider/INTEGER-or-REAL mapped order coordinates;
a numeric CLR key with a textual provider converter does not qualify. Scalar output values need not be numeric. Full-copy qualification additionally proves totality across
translated projections, predicates, ordering and nested scalar selections. Unproved arithmetic/domain
functions retain the reference so off-page division, overflow or domain errors cannot change a successful
direct page. Repeated Host transport additionally requires actual native CLR reader domains to match;
wide native decimals outside the full CLR decimal domain retain the reference.
Complex/entity output carriers, unproved converter/snapshot domains and other unqualified orders keep
the direct native reference. SQL Server
keeps its secondary-provider reference rather than acquiring an independent materialization subsystem.
No basis platform is allocated on the ordinary direct path.

### Maintenance and footprint comparison

Adding an origin-dependent condition requires updating the single existential proof owner and its
counterexample tests, not each provider. Adding a native order domain requires qualifying the copied
column semantics and typed transport once at the relevant provider seam. Shared algorithms, identity,
Host read-view validation, paging boundary meanings and cleanup remain authoritative.

The reverse candidate adds origin-capacity aggregation and ranking; it can reduce retained pairs and
subsequent edge scans when many origins converge. The basis adds one native temporary table, two zero-row domain observations, empty schema
copy, complete insertion, count and final page read plus cleanup. It retains the original reachability
relations and another complete projected copy. Small/simple queries can therefore favor the references.
The shared scan variant has no added order index, so page selection may scan and sort the stored
projection. SharedIndexed adds one complete ASC/DESC tuple only for actual native integer
coordinates with the same plain CLR types and a qualified full provider key budget. Unproved,
wide or transformed coordinates retain the shared scan; no prefix, digest or substituted identity is
introduced. Each effective expression, including any nullable CASE order, is already a copied physical
cell. The basis and index use the same raw native ASC/DESC terms and native NULL policy, so nullable
storage does not require a source NULL survey or an invented rank expression. Native NULL-row controls
compare both directions and reference positions. MySQL/MariaDB declare the key inline with empty CTAS, avoiding ALTER implicit commits;
PostgreSQL and SQLite use transactional native CREATE INDEX. Index construction, maintenance, pages
and cleanup are included in the same public-terminal diagnostic measurements. Presence of an index
does not itself claim that a particular optimizer chooses it. The Host path prepares one insert command and executes it once per captured row; those commands
and repeated bounded SELECT scans remain actual costs, not an assumed batched or indexed result.
Full comparisons must include all those copies, native work, network commands, process buffers and failure
cleanup. No CPU, wallclock, allocation or memory threshold is a pass/fail gate.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- An existential consumer requires origin-dependent admission or additional observable pair fields.
- A provider supplies a stronger native final-result carrier preserving arbitrary composed output shapes.
- Native comparison/converter behavior changes for a copied order domain.
- Diagnostic workload evidence supports changing a qualified production selection policy.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Reference/candidate execution and qualification are explicit.
- 2026-11-03: Recorded bounded native candidate qualification; ordinary references remain unchanged.
- 2026-11-03: Normalized Sources to the repository MADR profile, preserving
  the author-recorded retrieval dates, source commentary and proposed status.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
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
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.

### Implementation References

- [Existential qualification](../../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQueryExistential.cs).
- [Central native origin reduction](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphResultOriginLimit.cs).
- [Composed native basis](../../src/Doka.EntityFrameworkCore.Graph/Queries/Paging/GraphQueryPageBasis.cs).
- [Native provider consumers](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Queries/ProviderSetCandidateTests.cs).
- [Joint provider consumers and adversarial controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphSetCandidateTests.cs).

### Sources

- [SQLite CREATE TABLE AS](https://www.sqlite.org/lang_createtable.html#cteas) (primary source; retrieved 2026-11-02)
- [PostgreSQL 18 CREATE TABLE AS](https://www.postgresql.org/docs/18/sql-createtableas.html) (primary source; retrieved 2026-11-02)
- [MySQL 8.4 consistent nonlocking read boundaries](https://dev.mysql.com/doc/refman/8.4/en/innodb-consistent-read.html) (primary source; retrieved 2026-11-02)
- [MySQL 8.4 copied-column attributes](https://dev.mysql.com/doc/refman/8.4/en/create-table-select.html) (primary source; retrieved 2026-11-02)
- [MySQL 8.4 implicit commit boundaries](https://dev.mysql.com/doc/refman/8.4/en/implicit-commit.html) (primary source; retrieved 2026-11-02)
- [MariaDB generated-column determinism](https://mariadb.com/docs/server/reference/sql-statements/data-definition/create/generated-columns) (primary source; retrieved 2026-11-02)
- [EF Core 10.0.14 finalized SelectExpression updates](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore.Relational/Query/SqlExpressions/SelectExpression.cs) (primary source; retrieved 2026-11-03)
