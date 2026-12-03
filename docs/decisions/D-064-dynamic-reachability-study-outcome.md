---
id: D-064
status: implemented
date: 2026-12-02
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "V18 dynamic reachability feasibility and bounded native integration outcome"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-064 -- Keep dynamic reachability adoption separate from feasibility

## Context and Problem Statement

The accepted V18 study requires actual targeted exact closure, SV, SVA
and SVC implementations, dynamic source/sink maintenance and native
MariaDB/Doka/EF integration. Pure lookup speed cannot establish a product
advantage when freshness, graph copies, Host writes, rollback and recovery
are omitted. Conversely, additional supported algorithms are not by
themselves a maintainability defect. Their responsibilities and consumers
must be explicit.

The study now has independent Core oracles and actual native consumers.
Its process-local integration validates the complete current input before
using retained state. It does not publish a durable shared closure index
or introduce a public strategy setting. Product on-demand reachability
remains the previously agreed default.

## Decision Drivers

- Preserve exact current Host views, own executed changes and independent writers.
- Retain original identities, parallel edges and node/instance lifecycle.
- Keep one paper-derived maintenance implementation for pure and native consumers.
- Include full native IO, copies, writes, rebuild, validation and recovery costs.
- Distinguish exact support decisions, native fallback and unqualified adoption.
- Avoid CPU, latency, allocation or RAM pass/fail thresholds.
- Do not invent a version/commit proof to avoid real freshness costs.

## Considered Options

- Keep the product default and retain the qualified study as adoption evidence
- Adopt complete-input-validated process-local support state for the scalar profile
- Adopt durable shared closure or support state with a separate all-writer protocol

## Decision Outcome

Chosen option: "Keep the product default and retain the qualified study as adoption evidence",
because the executed study establishes feasibility, while its maintained
state does not reduce native IO relative to the equally validated C#
on-demand route. Its advantages cannot be separated from native execution
profile differences or generalized to larger application graphs.

This decision records the study interpretation. It does not authorize a
new production index or change an accepted default without operator review.

### Consequences

- Good, because all named candidates have real shared C# implementations and
  native evidence instead of being omitted or replaced with a paper summary.
- Good, because current-view validation, exact fallback and recovery boundaries
  remain visible and reproducible.
- Good, because no mandatory graph copy, support state, additional schema or
  public configuration appears in ordinary product use.
- Bad, because this integration profile still transports the complete scalar
  input on every supported warm answer and retains additional process state.
- Bad, because the measurements do not isolate per-candidate peak RAM or prove
  a universal production winner.
- Bad, because durable shared acceleration would require its own qualified
  publication, freshness and recovery contract before adoption.

### Confirmation

The complete native run finished on 2026-11-03 (Europe/Berlin) with all
77 study cases passing on MariaDB 12.3.3, Doka 10.6.2, EF Core 10.0.14
and MySqlConnector 2.6.2. The split is 35 current-view, fifteen online,
twelve workload, ten independent-process and five parallel-original
cases. The twelve Core study cases passed in the complete 99,674-case
Core run. The full native run has 3,384 passing cases and two failed
known driver-related controls; this record does not relabel it green
or qualify the study on other engines.

Reproduce by building the solution and experiment helper in Release and
running the study classes listed in the linked study report. Required
functional outcomes include seeded all-pairs oracle equality, actual
parallel-original removal, own EF/SQL/Graph writes, coordinated Host saves,
node/instance end and reintroduction, exact atomic-group net deltas,
restricted/native output fallback, pages/counts, cancellation invalidation,
independent-context snapshots and real OS-process recovery after committed
PrepareCapture or Activate. Process exit never substitutes for commit proof.

The twelve native workload cases emit 72 matched reports. Each route performs
220 pair calls and 96 Graph write calls in aggregate. The native public
reference uses 5,284 EF commands; each completely validated C# route uses
4,404. The identical IO of the C# on-demand and maintained routes is a
mandatory interpretation check: support lookup counts do not explain those
native IO savings. No elapsed, allocation or memory threshold gates tests.

## Pros and Cons of the Options

### Keep the product default and retain the qualified study as adoption evidence

- Good, because a useful runnable result is preserved without imposing an
  unsupported state/IO tradeoff on ordinary consumers.
- Good, because algorithm maintenance and source capture have separate shared
  owners and exact reference consumers.
- Bad, because applications do not automatically gain a new retained index;
  any adoption still needs a concrete qualified workload decision.

### Adopt complete-input-validated process-local support state for the scalar profile

- Good, because the demonstrated freshness method sees executed own changes,
  independent writers and rollback without assuming a hidden version source.
- Good, because the small scalar workload uses fewer native commands than the
  current complete public reference profile.
- Bad, because the same native IO reduction occurs without support trees;
  closure/SV/SVA/SVC add retained state and update work to that route.
- Bad, because every warm lookup still transports the complete graph input;
  the fixed scalar study does not qualify broad keys, arbitrary filters or
  an application-wide retained-index API.

### Adopt durable shared closure or support state with a separate all-writer protocol

- Good, because qualified transactional freshness could amortize full scans
  across reads and potentially share maintained state between processes.
- Bad, because original/support/closure rows and indexes become additional
  durable write and storage costs.
- Bad, because all actual writers, invalidation, incarnation, publication,
  unknown commit and cleanup need a demonstrated shared contract; this study
  does not establish that proposed durable representation.

## More Information

The prototype binds seed 1729, two SV/SVA supports, a reselection interval
of 64 and minimum SVC component size four. Both directions use SI source
trees with reverse affected preorder, successful forward filling and
rho 0.25. Original-edge identity prevents deletion of a parallel alternative.
SVC checks current bidirectional membership before using an old component
representative. Inconclusive support answers use exact residual search.

Actual native integration checks the mapped required Host instance, reads
complete scalar node/original inputs in the explicit Host read view and
applies exact input differences to the shared algorithm. Complete native
input transfer costs O(n + m) per call; sorting/comparing identities,
diff buffers and SI repair/rebuild are additional whole-operation costs.
Missing required
graph identity fails admission. Node-population changes rebuild state;
failed validation discards it. Public compositions and traversal restrictions
retain the exact native reference rather than filtering an unrestricted
closure after traversal. Own commits, retries and tracker handling remain
with the Host.

The matched native study gives targeted closure 202 support decisions and
18 residual searches; SV/SVA each 142/78; SVC 124/96. All five validated C#
routes read 11,873 admission/node/original rows and 195,412 logical identity
bytes. This profile creates no persistent or temporary study index tables.
Its original dictionary, two incidence lists, support trees, parent records,
representative map, validation arrays and diff/repair buffers remain real
owned state. Native short workloads perform at most twelve updates per
fresh index, so their equal SV/SVA counts do not measure periodic reselection;
the longer Core stream exercises that behavior.

BDN owns runtime and managed-allocation evidence for both pure and native
profiles. The structural study does not measure native held-row lock duration
or isolated algorithm peak RAM. See the report for native counts and limits.

The concrete maintenance change scenario is another identity component.
Native source qualification and canonical identity change together; the
shared support implications and SI tree maintenance remain their own rule
owner. A new traversal restriction qualifies native fallback rather than a
second partial semantics inside every support strategy. This separation
localizes changes without reducing the supported product surface.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- A concrete read/write workload justifies complete-input validation and retained state.
- A qualified all-writer version/capture contract can replace full input scans.
- A proposed durable representation supplies publication and recovery evidence.
- Broad-key/native comparison domains or restricted traversal are proposed for direct support.
- Isolated profiling or representative larger graphs materially change the measured tradeoff.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Executed Core and MariaDB study evidence recorded; product
  on-demand default retained and adoption explicitly left separate.
- 2026-11-03: Final full native run confirmed all 77 study cases; the two
  known driver-related controls remain visible outside the study subset.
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
- 2026-11-28: The study algorithms moved to `tests/Shared/Studies` and the
  study writer to a test helper application; the evidence is unchanged.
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
- 2026-12-02: The study code left the repository under D-073; the
  implementation references point to commit a6128b05c815, the last commit
  holding it. The decision and its evidence are unchanged.

### Implementation References

- [Study report and reproducible commands](../performance/dynamic-reachability.md).
- The study code at commit a6128b05c815, the last commit holding it, listed
  under Sources.

### Sources

- [Shared paper-derived algorithms at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/tree/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Shared/Studies/DynamicReachability) (primary source; retrieved 2026-12-02)
- [Core oracle and topology tests at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Doka.Graph.Tests/Studies/DynamicReachabilityStudyTests.cs) (primary source; retrieved 2026-12-02)
- [Current native view and lifecycle tests at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Studies/DynamicReachabilityNativeStudyTests.cs) (primary source; retrieved 2026-12-02)
- [Actual parallel original tests at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Studies/DynamicReachabilityParallelStudyTests.cs) (primary source; retrieved 2026-12-02)
- [Native workload diagnostics at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Studies/DynamicReachabilityWorkloadTests.cs) (primary source; retrieved 2026-12-02)
- [Actual online phase process-loss tests at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Studies/DynamicReachabilityOnlineStudyTests.cs) (primary source; retrieved 2026-12-02)
- [Independent writer process tests at a6128b05c815](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/a6128b05c815597ca6c695a73baab67538e2fa6c/tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Studies/DynamicReachabilityProcessStudyTests.cs) (primary source; retrieved 2026-12-02)
- [Hanauer, Henzinger and Schulz, Faster Fully Dynamic Transitive Closure in Practice, SEA 2020](https://drops.dagstuhl.de/storage/00lipics/lipics-vol160-sea2020/LIPIcs.SEA.2020.14/LIPIcs.SEA.2020.14.pdf) (primary source; retrieved 2026-11-02)
  Section 3.2.
- [Hanauer, Henzinger and Schulz, Fully Dynamic Single-Source Reachability in Practice, authors' v3](https://arxiv.org/pdf/1905.01216) (primary source; retrieved 2026-11-02)
  Section 3.2.
