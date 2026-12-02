---
id: D-065
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Structural comparison strategy and ownership boundaries"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-065 -- Bind qualified comparison routes to the actual request

## Context and Problem Statement

The retained V05/V06/V11/V15 comparisons require executable reference and
candidate routes with the same input, Host view and shared execution limits.
A selectable helper without a productive consumer does not implement a
comparison. Process-wide strategy flags could change another context's search
while it is running. Publishing every research choice as application API would
create a support contract before its performance and maintenance conclusion.

## Decision Drivers

- Central identity, admission, cost/time and budget authorities.
- Actual native consumers with explicit, operation-local state ownership.
- Preserve normal public behavior and avoid unrequested optional state.
- Compare complete reads, writes, memory owners, cleanup and maintenance.
- Retain independent semantic and adversarial failure evidence.
- No hardware- or load-dependent performance gates.

## Considered Options

- Bind immutable internal qualified choices to each actual request
- Change ambient process-wide algorithm switches for comparison runs
- Publish every comparison axis as public application configuration

## Decision Outcome

Chosen option: "Bind immutable internal qualified choices to each actual request",
because references and candidates can share the actual native binding and
execution contract without changing concurrent callers or promising a public
research configuration surface.

The EF-free internal algorithm-options record is extended by the responsible
slice. Effective-budget resolution preserves the selected immutable record;
resolving an unlimited request must not silently discard its selected route.
Only implemented choices with active native/Core consumers are declared.
The normal public request retains its existing defaults and allocates no
optional comparison collector.

Canonical discovery rounds use native full-key equality and parameterized
first-discovery ordinal ranges. Static two-sided hops complete layers and
retain stable original-edge witnesses. Read-ahead prepares bounded raw
addresses and defers actual edge examination and feature validation. Its
bounded indexed cache has comparer-independent rollback and cleanup. Native
journey diagnostics close after the actual native source owner, not only the
Core solver. These are implementation boundaries of the accepted comparisons,
not automatic promotion of a candidate to a new production default.

### Consequences

- Good, because each comparison consumes the same actual Host mapping, source
  and rule authorities while state remains local to its invocation.
- Good, because optional collectors and speculative pages do not become normal
  application overhead or cross-call caches.
- Bad, because native IO and storage variants still require separate target
  qualification; a common option record does not prove native equivalence.
- Bad, because the bounded linear prefetch lookup and raw-address-only policy
  have concrete workload costs that must remain visible in the comparison.

### Confirmation

Build the .NET 10 solution and execute the linked Core and native comparison
classes on current binaries. Expected functional outcomes are independent
shortest-hop parity, exact literal native answers, actual early raw-address
reads, zero remaining owned state after completion/failure, unchanged Host
transaction ownership, and both journey optima with matching hop ties.

Adversarial checks must include unequal bidirectional layers, transition-budget
exhaustion, cancellation after an executed native canonical-frontier reader,
independent read/cleanup failures, a comparer becoming throwing during
prefetch preparation, and complete profile coverage. A returned callback or
an existing test file is not an executed success record. Diagnostic command,
record, capacity and copy counts have no performance winner threshold.

## Pros and Cons of the Options

### Bind immutable internal qualified choices to each actual request

- Good, because simultaneous contexts retain independent choices and observers.
- Good, because actual consumer integration can be verified without public knobs.
- Bad, because internal selection still needs explicit propagation and tests;
  dropping it during request resolution would select the wrong route.

### Change ambient process-wide algorithm switches for comparison runs

- Good, because one process can select an implementation with little plumbing.
- Bad, because parallel operations can observe another caller's choice or
  collector and corrupt both semantics and measurement attribution.

### Publish every comparison axis as public application configuration

- Good, because applications could select each implementation explicitly.
- Bad, because unqualified research combinations become maintained consumer
  contracts and IDE surface before evidence supports their adoption.

## More Information

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- Native qualification shows that a declared candidate changes complete results
  or cannot preserve its required Host/budget/failure contract.
- Diagnostic full-workload evidence supports changing a default or exposes a
  missing productive candidate dimension.
- A real application requires a supported algorithm configuration contract.
- The bounded prefetch index becomes a measured bottleneck and an ownership-safe
  alternative demonstrates a better whole-footprint result.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Request-local consumers, reference/candidate fixtures and
  comparer-independent ownership were implemented; this records implementation
  facts and does not change the proposed status or imply operator approval.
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
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.

### Implementation References

- [Algorithm options](../../src/Doka.Graph/Execution/GraphAlgorithmOptions.cs).
- [Effective option resolution](../../src/Doka.Graph/Execution/GraphQueryOptions.cs).
- [Structural routes and checks](../performance/structural-search-candidates.md).
- [Comparison contract](D-004-maintainability-review-of-candidates.md).

Evidence basis: Repository evidence and the accepted comparison contracts only.

### Sources

- No external sources; repository evidence only.
