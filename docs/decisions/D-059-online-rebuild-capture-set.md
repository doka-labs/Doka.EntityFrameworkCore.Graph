---
id: D-059
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Online rebuild capture, committed Host phases and durable recovery"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-059 -- Use exact target ownership as the online capture progress set

## Context and Problem Statement

Online rebuilding must preserve a complete active guard while creating a
replacement. A background copy of an earlier snapshot can resurrect deleted
originals or overwrite intervening changes. An uncommitted callback result
cannot authorize dependent phases. Instance retirement and recreation must
not let an earlier invocation control a new instance with the same public key.

The existing adjacency owner already retains complete native original and
endpoint witnesses. It atomically maintains retained generations with actual
Graph writes and coordinated Host saves. The online design should consume
these owners rather than create an independently interpreted change payload.

## Decision Drivers

- Exact identity, native comparison and original-to-arc attribution.
- Continuous complete active protection and bounded build transactions.
- One shared transition protocol with narrowly owned native admission.
- Host-owned context, transaction, commit and retry boundaries.
- Explicit durable recovery after interruption, cancellation or unknown commit.
- Optional schema and no online allocation for ordinary graph mappings.

## Considered Options

- Capture typed change records and replay a snapshot into a shadow generation
- Maintain an exact partial target and fill current missing owners in bounded phases

## Decision Outcome

Chosen option: "Maintain an exact partial target and fill current missing owners in bounded phases",
because existing exact original witnesses can represent completed capture work
without a second event codec, tombstone lifetime or durable physical-key cursor.
This choice does not remove the requirement to protect all actual writers.

Explicit `EnableOnlineRebuild()` adds only the scope ownership/progress tuple.
An opaque random 32-byte token binds invocation ownership, including instance
retirement/recreation. Generation and previous-generation counters retain the
actual native counter capacities; they are not public job handles.

### Consequences

- Good, because inserts, removals, changed endpoints and Host saves consume
  the same exact generation-maintenance rules as ordinary adjacency writes.
- Good, because bounded current anti-joins avoid stale offsets and snapshot
  resurrection while the active complete generation remains available.
- Bad, because capture adds target writes, indexes and storage until cleanup;
  the full footprint must include that amplification.
- Bad, because each build batch needs compatible Host writer admission and a
  commit before a dependent phase. Native contention remains observable.

### Confirmation

Qualification uses the public phase runner on actual provider databases.
The success case must contain more originals than one build batch and real
Graph and Host-save changes between committed phases. Validate both the
authoritative relation and the published derived relation afterward.

Negative cases cover no commit, wrong binding, swallowed `ExecuteAsync`
failure, multiple use, cleanup failure after activation, process loss,
canceled forward work and unavailable committed activation evidence.
Read-only recovery inspection must perform no activation or cleanup.
An explicitly requested recovery uses a new Host transaction and the
current durable ownership tuple; it never replays activation.

The implementation references below describe current code and executable
tests. Their presence is not a claim that native qualification has passed.
Execution results belong to the provider qualification records.

## Pros and Cons of the Options

### Capture typed change records and replay a snapshot into a shadow generation

- Good, because append-only change records can decouple a long source scan
  from writer admission and provide an explicit replay high-water mark.
- Bad, because every native identity domain needs a deletion-safe event
  representation, replay ordering, cleanup ownership and recovery proof.

### Maintain an exact partial target and fill current missing owners in bounded phases

- Good, because completed-copy and live capture share native target ownership,
  original foreign keys and existing mutation/rollback semantics.
- Bad, because the build query needs an exact current anti-join on every
  selected native layout, and all writers must participate in target upkeep.

## More Information

`PrepareCapture` allocates a monotone replacement generation, binds the
opaque ownership token and leaves the old complete generation active.
Ordinary writes maintain both the active and incomplete target generation.
Only the incomplete target is exempt from a pre-existing full before-image
coverage requirement. Its actual after-state still follows exact identities,
direction, original witnesses and native constraints.

Each `Build` phase closes writer admission for one bounded batch, reads
current authoritative owners missing from the target and inserts their
complete derived representation. Compact isolated nodes are included.
The 64-owner bound applies to returned/copied rows and application retention,
not database rows examined or native lock coverage. The anti-join can revisit
copied originals; the MySQL current-read owner also acquires scoped native
evidence before copying. These scans and locks remain real maintenance costs.
There is no managed identity comparison, offset cursor or historical source
snapshot whose deleted rows could be reintroduced. Durable target rows are
progress; an exhausted anti-join establishes the built phase. A supported
nonlocal Host transition may repopulate the target under its separately
declared complete Host-save boundary.

`Activate` requires committed build completion, validates exact target
coverage under final writer admission and publishes coverage, active
generation and durable phase atomically. `Cleanup` follows a fresh committed
activation observation and retires obsolete storage under native ownership.
Normal cleanup is repeated in separately committed batches of at most 64
private physical rows, including generation records, in foreign-key dependency
order. Before the first partial delete, the same transaction installs private
stage `Cleaning` (value 6). Only this coherent replacement-active stage excludes
obsolete generations from complete writer, Host-save and validation ownership;
the active generation remains strictly complete. Remaining obsolete rows form
durable progress, and each cleanup batch advances the committed revision.
The final exhausted batch installs `Cleaned`. Cancellation, a lost response
or process interruption during cleaning leaves explicit cleanup recovery;
recovery repeats the same bounded phases. No public job or cursor is added.
Retired compact witnesses still retain native foreign keys. Structural writes
withdraw affected obsolete dependencies before authoritative DML without
requiring complete retired coverage or repopulating retired rows. A protected
node retirement can also cascade through originals whose obsolete arcs are
already absent. Its existing strong boundary therefore drains obsolete scoped
original dependencies before removing the addressed node map. That mutation
can retire more obsolete rows than one cleanup batch; the 64-row limit applies
to explicit normal cleanup phases, not concurrent structural mutations.
An activated but uncleaned owner cannot be overwritten by another preparation.
Preview reports its recovery prerequisite before a new online attempt.
`Abort` is permitted only when the replacement is provably inactive; it
preserves the complete active generation. Unknown activation never
authorizes deleting either potentially active relation.

Compatible contexts can expose different populations through late-bound EF
filters. Activation therefore validates all complete retained generations,
not only the new target, against the current authoritative phase source.
Ordinary derived reads independently qualify source eligibility: filter-free
metadata needs no preparation; filtered sources prepare an unscoped native
scalar projection without executing SQL. The actual EF runtime input map is
borrowed until preparation completes, excluding Graph's own layout publisher,
then released together with the command and context reference. Inspection
after preparation includes parameters registered after the layout publisher
and inputs pruned from the final SQL. No contextual values are serialized,
logged or cached across calls.

Only repeatable native eligibility without contextual inputs can consume
stored adjacency. Otherwise the same public query uses its authoritative
direct source, preserving current EF and explicitly mapped source filters.
The decision is cached once within the read source, including a negative
decision. Static native filters retain the derived path; different compatible
contexts remain supported without a new population-binding precondition.

The invoking maintenance binding remains outside a Host transaction so
commit verification can make a new current observation. Each phase receives
its provider-qualified isolation. Compatible contexts may be reused after
their transaction completes. Returning from the runner or releasing a
Graph savepoint alone supplies no commit evidence.

Every phase advances a positive durable revision, including consecutive
nonfinal builds that retain the same capturing stage. Fresh commit
verification compares that revision as well as ownership, generation and
publication state. Otherwise a rolled-back batch would be indistinguishable
from the preceding committed capture. The actual borrowed phase transaction
must also have completed; checking only the invoking context would miss a
still-active transaction on another compatible Host context.

Phase admission and closure share one synchronized owner. It publishes a
drainable task before the native async method's synchronous prefix starts,
seals when the runner returns or throws, and drains every admitted operation
before failure recovery. A retained phase cannot start afterward. No lock
is held over native IO. An Abort response lost after commit requires a new
current observation; pre-Abort facts cannot certify the final recovery state.

Failure metadata retains the original exception and affected phase rollback
disposition, plus independent activation and recovery facts. Required
failure recovery uses a token independent of canceled forward work.
An activated replacement can remain active when cleanup fails. A later
explicit recovery inspects the durable token rather than reusing a stale
phase object or relying on process-local last-operation state.

### Re-evaluation Triggers

- Native anti-join plans or capture write amplification dominate a measured workload.
- A relevant writer cannot atomically maintain the partial target.
- A provider cannot preserve the complete active generation during bounded phases.
- A required maintenance use case needs durable resumable build scheduling.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Recorded implemented capture candidate, durable phase revisions,
  retained-generation validation and explicit native scan/lock costs.
- 2026-11-02: Bounded normal cleanup and explicit recovery by physical-row
  batches, with durable withdrawal of obsolete complete writer ownership.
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

- [Shared phase contract](../../src/Doka.EntityFrameworkCore.Graph/Maintenance/GraphRebuildPhase.cs).
- [Atomic phase ownership](../../src/Doka.EntityFrameworkCore.Graph/Maintenance/GraphOnlinePhaseExecution.cs).
- [Shared invocation and recovery](../../src/Doka.EntityFrameworkCore.Graph/Maintenance/GraphMaintenance.Online.cs).
- [Portable generation transitions](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/Adjacency/GraphRelationalAdjacencyState.Online.cs).
- [Native missing-owner query](../../src/Doka.EntityFrameworkCore.Graph/Storage/Relational/Mutations/GraphRelationalDbMutationStore.Online.cs).
- [Public provider acceptance](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Maintenance/ProviderOnlineRebuildTests.cs).
- [Committed batch and actual transaction proofs](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Maintenance/ProviderOnlineRebuildTests.CommitProof.cs).
- [Retained phases and lost recovery responses](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Maintenance/ProviderOnlineRebuildTests.FailureProtocol.cs).
- [Actual native source eligibility](../../src/Doka.EntityFrameworkCore.Graph/Traversal/Relational/Adjacency/GraphDerivedReadEligibility.cs).
- [Native read-family eligibility acceptance](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphDerivedReadEligibilityTests.cs).

### Sources

- [EF Core 10.0.14 runtime parameter registration and evaluation](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore/Query/QueryCompilationContext.cs#L204-L265) (primary source; retrieved 2026-11-02)
- [EF Core 10.0.14 global filter expansion](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore/Query/Internal/NavigationExpandingExpressionVisitor.cs#L170-L191) (primary source; retrieved 2026-11-02)
- [EF Core 10.0.14 command preparation without query execution](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore.Relational/Query/Internal/SingleQueryingEnumerable.cs#L125-L136) (primary source; retrieved 2026-11-02)
