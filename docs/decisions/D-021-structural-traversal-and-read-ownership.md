---
id: D-021
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Structural traversal, bounded read ownership and stable path results"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-021 -- Share structural expansion with explicit read and result ownership

## Context and Problem Statement

The accepted graph contract includes reachability, direct neighbors and
edges, ordinary path witnesses and paths with the fewest edges. It also
requires qualified identity, traversal restrictions distinct from output
filters, bounded search and explicit exploratory results. A public host
entity or a copied complete graph is not a required input to these queries.

The core needs a concrete bridge to native storage without taking ownership
of a host context, introducing a public read session or assuming that a
CLR string comparer reproduces a database collation. Read buffers, search
records and returned data also need distinct owners. Correct counters
alone do not prevent premature release, an unaccounted projection or an
exception during disposal from hiding the original failure.

This decision defines the concrete bridge and structural reference engine.
The source design realizes the accepted behavioral contract; this technical
proposal remains subject to explicit user acceptance. Runtime evidence is separate. Native recursion, database worksets
and relational composition retain their separately qualified routes.

## Decision Drivers

- Keep direction, admission, visited identity and result meaning consistent
  across structural operations.
- Keep ordinary boolean and set queries free of predecessor histories.
- Read bounded projections and close native readers before dependent work.
- Reserve retained capacity before constructing an owned graph record.
- Preserve original edge identity and orientation in a stable witness.
- Transfer valid exploratory output without allocating a new result after
  the budget has already stopped the search.
- Keep provider-specific read protocols outside the semantic engine.

## Considered Options

- Operation-bound read source with owned batches and shared BFS expansion
- Independent readers and traversal implementations for every terminal
- Materialize a complete host graph before each traversal

## Decision Outcome

Chosen option: "Operation-bound read source with owned batches and shared BFS expansion", because
one structural expansion rule can serve distinct result states while an
explicit read boundary isolates native identity, IO and resource ownership.

The internal read source is bound to one definition, store, graph instance
and compatible read view. Node inspection returns existence, admission and
a canonical key under the qualified native identity. Edge projections use
that same canonical domain. The source supplies the qualified comparers;
the core does not invent an ordinal replacement for native equality.

A narrow edge cursor yields an owned bounded batch or a null end marker.
No new batch is needed merely to prove end of input. Actual transition
checks consume search work at the point where they happen, including
rejected transitions. Static data prefetch does not conceal evaluations.

### Consequences

- Good, because common structural semantics have one implementation owner
  while providers retain control over projection and reader protocols.
- Good, because a boolean or set answer does not pay for an unused path
  arena, complete host entities or repeated full path prefixes.
- Good, because explicit batches and result owners make budget acquisition,
  lifetime transfer and exceptional cleanup reviewable.
- Bad, because a provider must prove canonical identity and batch/reader
  guarantees rather than relying on an interface name as qualification.
- Bad, because independent visits, frontier entries, projection rows,
  witnesses and output copies all require correct capacity accounting.
- Bad, because exact streaming can yield a prefix and later throw; callers
  requesting honest partial completion must use the exploratory terminal.

### Confirmation

Required core checks use independent small-graph relation matrices and
fewest-hop expectations, supplemented by adversarial controlled sources:

- Both directions, directed/undirected/mixed edges, opposite edges,
  parallel identities, self-loops, isolated nodes and cycles.
- Missing required start or target, including an excluded start or an
  output filter that could otherwise produce an immediate empty answer.
- Canonical aliases and qualified equality without a per-edge admission
  lookup. Excluding the anchor from output must not suppress expansion.
- Output filters preserve intermediate nodes; traversal restrictions can
  remove them. No remaining-tie canonical winner is promised.
- A path retains original edge identities and orientations after read
  buffers are cleared or a later query executes.
- Projection and cursor capacity is acquired before materialization;
  exact-capacity end-of-input proof needs no invented extra record.
- High-degree nodes use bounded batches with no open native reader during
  dependent work and no endpoint inspection query for every edge.
- Exact stream time starts on first demand and includes consumer pauses,
  demonstrated with a deterministic fake clock rather than sleeps.
- Early stream disposal, cancellation, budget stops and primary plus
  cleanup faults release all owners and preserve original exceptions.
- An incomplete negative answer remains unknown. A path candidate is
  exposed only after its complete witness fits within the shared scope.

On 2026-10-29 the independent Release structural snapshot passed all
12,169 cases using SDK 10.0.403 and runtime 10.0.14. This includes 8,765
traversal/path/ownership cases and 3,404 earlier component cases, with no
failures, skipped cases or reported build warnings. The command was
`dotnet test Doka.Graph.slnx --configuration Release`. A source-only copy
isolated that verified boundary from concurrent weighted implementation.

The test review added a five-node counterexample distinguishing minimum
hops from depth-first discovery, qualified edge-identity propagation,
actual host-cap forwarding and failure after reconstruction had begun.
The last test's initial assertion assumed a Flatten exception order that
the contract never promised. Its corrected assertion verifies the original
primary and both cleanup exception objects independent of their order.
The complete corrected suite passed independently.

Core fixtures do not establish native database support, SQL composition
or server-version qualification. Shared-owner changes in later solvers
require their own structural regression run. No CPU, allocation or
memory-size threshold is a test gate.

## Pros and Cons of the Options

### Operation-bound read source with owned batches and shared BFS expansion

- Good, because IO mechanics and semantic expansion can change locally
  without duplicating direction or admission rules across operations.
- Good, because specialized boolean, set and witness states consume only
  the information needed for their requested answer.
- Bad, because ownership transfers and partial completion need explicit
  contracts and negative tests at each handoff.

### Independent readers and traversal implementations for every terminal

- Good, because a single terminal can initially use a direct specialized
  read loop with few shared types.
- Bad, because canonicalization, direction, budgets and cleanup rules can
  drift between boolean, set and path implementations.
- Bad, because correcting a shared rule can require coordinated changes
  in several readers and algorithms.

### Materialize a complete host graph before each traversal

- Good, because a local immutable graph can simplify repeated traversal
  within a separately justified and bounded in-memory workload.
- Bad, because requiring that copy adds unrelated host columns, records
  and IO to a query that may stop after inspecting very little data.
- Bad, because the copy requires its own read-view, memory and native
  equality proofs and does not itself provide relational output.

## More Information

#### Required references and structural results

Qualify required references before treating an excluded start as an
ordinary negative answer. An admitted existing node reaches itself by an
empty path, including an isolated node. The usual reachable set excludes
the anchor from output while still expanding it; an explicit option can
include it. An undirected original has two usable orientations, except
for its self-loop. Two directed opposite originals stay independent.

The shared BFS expands admitted transitions. A pure output predicate acts
on the result and cannot prune an intermediate traversal node. Ordinary
path search may reuse the first BFS witness. Fewest-edge search proves
its hop optimum; no additional canonical choice is implied after ties.

#### Ownership and accounting

The core reserves cursor administration before opening. A batch owns its
administration and appended scalar projections, acquiring capacity before
constructing a complete projection. Failed construction compensates its
reservation. Disposal clears payload references and releases capacity
without checking a canceled token or expired deadline.

Visits, frontier entries, predecessor records and independent output
copies are acquired before insertion. Popping the frontier transfers its
record to active expansion until that expansion completes. Releasing it
while still in use would understate retained state. An alias of one record
is not another stored record; a separately held copy is. Unused array
capacity remains a footprint concern rather than an occupied logical
record. Fixed operation control metadata is not an unbounded graph store.

Path reconstruction follows stable predecessor indices and stores original
edge identity plus orientation. It does not repeatedly copy path prefixes
or overwrite history still needed by another witness. Boolean and set
modes have no predecessor arena. Returned paths own stable result data.

Exploration builds its result records under the same execution scope as
the search. A stop transfers already owned results rather than creating
an unaccounted list from visited state. A missing candidate on incomplete
search is unknown, not proof that no route exists. Only budget exhaustion
becomes an exploratory stop; cancellation and IO or cleanup failures remain
exceptions. A partial path is never presented as a complete witness.

#### Exceptional cleanup and streaming

All owners are attempted during cleanup. When primary work and cleanup
both fail, preserve both original exception objects in an aggregate. A
single failure keeps its identity and stack. An asynchronous disposal
failure must not silently replace the failure that triggered cleanup or
turn incomplete work into successful exploratory completion.

An exact asynchronous stream creates its execution scope on first demand.
Its time budget continues through consumer pauses. A later demand may
therefore throw after earlier values were returned. Early disposal cleans
up the live owners. This private iterator state is not a public resume
contract and does not introduce a snapshot manager.

Relational joins, projections, filters, ordering, paging and exact counts
remain provider-qualified output routes. Converting a CLR list to a
queryable is not a substitute for the accepted native composition contract.

### Re-evaluation Triggers

- A qualified native route cannot satisfy the bridge's identity, reader
  or accounting promises without changing its actual execution protocol.
- A concrete weighted or journey solver needs another state discipline;
  it must consume common rules without forcing BFS into a universal engine.
- A full-footprint comparison shows an avoidable retained copy or IO cost
  in a proven equivalent structural route.
- A new source needs an ownership guarantee not expressible by these
  concrete cursor and batch lifetimes.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recording context: after a focused
  architecture review of the structural bridge and ownership boundaries.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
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

The internal [read source](../../src/Doka.Graph/Traversal/IGraphReadSource.cs)
and [bounded batch](../../src/Doka.Graph/Traversal/GraphEdgeBatch.cs)
are consumed by [BFS](../../src/Doka.Graph/Traversal/BreadthFirstSearch.cs)
and the [terminal coordinator](../../src/Doka.Graph/Traversal/GraphTraversal.cs).
[Path reconstruction](../../src/Doka.Graph/Paths/GraphPathReconstruction.cs)
produces an owned [path](../../src/Doka.Graph/Paths/GraphPath.cs).
The [cleanup owner](../../src/Doka.Graph/Traversal/GraphReadCleanup.cs)
preserves original failures and distinguishes cleanup from a budget stop.

Independent executed checks are the
[traversal tests](../../tests/Doka.Graph.Tests/Traversal/GraphTraversalTests.cs),
[path tests](../../tests/Doka.Graph.Tests/Paths/GraphPathTests.cs) and
[read ownership tests](../../tests/Doka.Graph.Tests/Traversal/GraphReadOwnershipTests.cs).
Their controlled source is a core fixture, not a database adapter.
The shared budget component is documented in
[D-019](D-019-shared-search-budget-execution.md). Structural identity and
rules are documented in [D-016](D-016-structural-identity-and-graph-rules.md).
The accepted operation groups and independent oracle requirements remain
in [D-005](D-005-contract-and-acceptance-case-traceability.md).

Evidence basis: Repository contract and architecture reasoning only.

### Sources

- No external sources; repository evidence only.
