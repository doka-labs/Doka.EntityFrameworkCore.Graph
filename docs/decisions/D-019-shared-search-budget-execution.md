---
id: D-019
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Concrete shared execution of optional search budgets"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-019 -- Execute search budgets with one shared operation scope

## Context and Problem Statement

The accepted budget contract has three independently optional dimensions:
elapsed execution time, examined transitions and retained logical search
records. Calls may override host defaults but cannot bypass hard caps.
Search preprocessing, repeated rounds, reconstruction and requested
page/count work contribute to one logical answer and must not reset its
limits. Query construction precedes execution and consumes no time budget.

Budget failures now use the common `GraphException.Code` hierarchy with
BudgetExceeded and retain the actual resolved options as `EffectiveLimits`.
This adds diagnostic evidence, not another budget engine or retry allowance.

This record proposes the concrete core implementation of those existing
requirements. The shared counting specification in
[D-002](D-002-shared-search-resource-accounting.md) remains distinguishable
from acceptance of this implementation proposal. Tests or existing code
do not grant acceptance by themselves.

## Decision Drivers

- Enforce the same host limits across algorithms and native commands.
- Reserve capacity before materializing Graph-owned records or starting
  the next actual transition examination.
- Preserve normal unbounded operation without unnecessary counters,
  timers or per-transition measurement objects.
- Keep deadline/cancellation checks separate from cardinal acquisition
  and cleanup.
- Prevent counter overflow and concurrent overbooking with one numeric
  implementation rather than repeated solver-specific rules.
- Preserve exact versus exploratory answer semantics at budget stops.

## Considered Options

- One shared scope with independent optional dimension counters
- Independent counters and timeouts in every algorithm or command

## Decision Outcome

Chosen option: "One shared scope with independent optional dimension counters", because
the operation can preserve one accounting boundary through preprocessing,
search, reconstruction and output preparation without charging unrelated
dimensions or restarting limits at internal handoffs.

Resolve each dimension once: use the call value when present, otherwise
the host default, then apply the stricter hard cap when present. A hard
cap still applies when both call and default are absent. Reject invalid
negative values. Do not invent a numeric limit for an absent dimension.

### Consequences

- Good, because switching solver or issuing another database command
  cannot create a new budget for the same answer.
- Good, because optional counters need no per-record lease objects and
  unconfigured dimensions need no counting work.
- Good, because one atomic capacity primitive prevents overbooking and
  provides common overflow/underflow rules.
- Bad, because every owner must report the actual logical records it
  retains, including copies, frontiers, projections and stable witnesses.
- Bad, because native routes must separately prove equivalent enforcement
  before advertising a requested budget combination.
- Bad, because optional atomic accounting and deadline checks add work
  when the host requests those limits; this is not a byte/RAM guarantee.

### Confirmation

Required deterministic tests include:

- Resolve each dimension under absent/default/call/cap combinations;
  an omitted or generous call must not bypass a hard cap.
- Reject invalid values and test zero, exact equality and long maximum
  boundaries without overflow or partial failed acquisition.
- Share work and retained capacity across internal subphases. Rejected
  transitions still consume examined work; work is not refunded merely
  because a later result is discarded.
- Concurrent bounded reservations never exceed the cap. Contention in
  the accounting implementation does not count as another transition.
- A fake monotonic TimeProvider advances explicitly through execution
  and consumer pauses. No test relies on sleep, CPU speed or timing
  thresholds. An absent time limit makes no clock calls.
- Test timestamp wrap and large integer comparisons without floating
  rounding or signed counter overflow.
- Time or cancellation prevents further work, but retained-record release
  remains possible during cleanup. Detect invalid release/underflow.
- Exact cardinal exhaustion does not prohibit a final proof check that
  requires no new transition or record.

Algorithm-level and native qualification remain required separately:
all real owners must reserve before creating their data, release only
after use, preserve original failures and report honest completion.

On 2026-10-29 the independent Release run using SDK 10.0.403 and
runtime 10.0.14 passed all 119 execution-scope cases. The complete current
core suite passed 3,283 cases with none failed or skipped and no reported
build warnings. This confirms the implemented counter/policy component,
not complete traversal or native enforcement. The command was
`dotnet test Doka.Graph.slnx --configuration Release`.

## Pros and Cons of the Options

### One shared scope with independent optional dimension counters

- Good, because the effective policy and consumed capacity have one
  authority, independent of the chosen search implementation.
- Good, because the transition unit is a concrete edge/direction/state
  attempt, rather than an incidental array, SQL row count or command.
- Bad, because a correct counter cannot infer a missing ownership report
  from an algorithm or provider.
- Bad, because the operation must maintain the scope through every
  contributing stage and distinguish handoff from a simultaneous copy.

### Independent counters and timeouts in every algorithm or command

- Good, because a local algorithm can initially enforce its own simple
  frontier limit or command timeout with few dependencies.
- Good, because a provider can use a suitable native mechanism directly.
- Bad, because multiple local maxima do not enforce a shared host cap
  or one cumulative deadline across the complete answer.
- Bad, because frontier-only state limits miss visited records, stable
  witnesses, read buffers and reconstruction copies.
- Bad, because resetting on retries or handoffs makes an apparently
  bounded call consume unbounded aggregate work.

## More Information

#### Clock and cardinal units

Time begins at actual terminal execution or first asynchronous stream
demand. It includes work, database waits and consumer pauses until the
operation completes. Use a monotonic TimeProvider timestamp rather than
the domain's DateTime UTC interpretation. Only configured time limits
need clock acquisition. Wide integer products compare elapsed timestamp
units with budget ticks without relying on floating rounding. The time
source must obey its monotonic contract; cleanup and interruption remain
cooperative and do not promise an instantaneous return deadline.

One transition unit is examination of a concrete original edge in one
direction from one search state. Repeated rounds and rejected attempts
still count. Reading a projection alone is not an examination. A route
that performs the actual transition check while reading must account for
that examination at that point rather than claiming it happened later.

Retained capacity counts logical Graph-owned records, including separately
stored frontiers, visits, witnesses, projections, native work rows and
output copies. Aliases of the same logical record are counted once;
independent copies count while both are needed. Unused array capacity
is not a live logical record, but its bytes remain part of footprint
diagnostics. Driver buffers and database-internal state do not silently
turn this record limit into a process-memory guarantee.

#### Acquisition, cleanup and native qualification

Cardinal counters acquire before increasing their live/consumed count.
Compare against remaining capacity before addition, with atomic bounded
reservations where internal consumers can overlap. Cleanup release does
not check a deadline or canceled token. Releasing accounting is distinct
from disposing a reader or removing retained payload references.

The scope holds no reader, timer or host transaction and needs no public
session lifecycle. The operation owns those resources. Absent dimensions
are not reported as measured zeros merely because their counters were
not enabled.

An elapsed checkpoint checks time/cancellation, not whether a cardinal
counter equals its cap. Cardinal exhaustion blocks the next necessary
acquisition; it does not invalidate a completed negative proof or a
result requiring no further record. Exact queries propagate budget
exhaustion distinctly; explicit exploration can report only actually
proved findings and completion.

The scope retains the same immutable resolved options instance and supplies it
to its owned budget failures. Independently constructed public failures carry
explicit limits but no execution ownership. Exploration accepts only the same
scope's forward failure; a known cleanup-origin failure remains ineligible,
even when relayed later or annotated with completed-boundary information.
The Code, precise Budget and EffectiveLimits properties do not reset counters,
invent absent dimensions or establish completion. See proposed
[D-037](D-037-common-failures-and-boundary-metadata.md).

A provider command timeout or output LIMIT is not equivalent to this
shared contract. A native route either enforces the complete requested
combination, selects a qualified alternative or reports the missing
capability before effects. No unrestricted graph materialization is
introduced solely to manufacture counter statistics.

### Re-evaluation Triggers

- A real execution owner cannot account before materializing its records.
- A native route needs reservations spanning commands or temporary work
  relations beyond the implemented scope handoff.
- A concrete concurrent algorithm requires a different ownership protocol.
- Diagnostics demonstrate that accounting dominates a configured search
  workload and a qualified equivalent implementation can improve it.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Concrete execution proposal recorded under the previously accepted optional-budget contract.
  It does not infer acceptance or native enforcement from code presence.
- 2026-10-29: Independent deterministic counter/policy tests passed after performance, concurrency and test review.
  Three test-coverage gaps were closed; proposal status and native qualification remain separate.
- 2026-10-30: Recorded actual effective-limit retention and unchanged execution/cleanup-origin identity tests.
  The 58,041-case Core run passed; separate composed foundation evidence does not qualify active model integration.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [GraphQueryOptions](../../src/Doka.Graph/Execution/GraphQueryOptions.cs) resolves the optional dimensions and hard caps.
- [GraphExecutionScope](../../src/Doka.Graph/Execution/GraphExecutionScope.cs) and [GraphBudgetCounter](../../src/Doka.Graph/Execution/GraphBudgetCounter.cs) implement shared time, transition and retained-record accounting.
- [GraphBudgetExceededException](../../src/Doka.Graph/Execution/GraphBudgetExceededException.cs) preserves Code=BudgetExceeded, the precise dimension and actual EffectiveLimits.
- [Deterministic execution tests](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.cs) cover numeric, fake-clock, cleanup and concurrency boundaries.
- [Failure contract tests](../../tests/Doka.Graph.Tests/Failures/GraphFailureContractTests.cs) check explicit limits, original failure identity and immutable metadata.

The shared normative counting proposal is
[D-002](D-002-shared-search-resource-accounting.md); relevant accepted
groups in [D-005](D-005-contract-and-acceptance-case-traceability.md)
include V006, V007, V031, V079, V093, V120 and V127.

### Sources

- [Microsoft: TimeProvider.GetTimestamp](https://learn.microsoft.com/en-us/dotnet/api/system.timeprovider.gettimestamp?view=net-10.0) (primary source; retrieved 2026-10-29)
- [Microsoft: TimeProvider.GetElapsedTime](https://learn.microsoft.com/en-us/dotnet/api/system.timeprovider.getelapsedtime?view=net-10.0) (primary source; retrieved 2026-10-29)
