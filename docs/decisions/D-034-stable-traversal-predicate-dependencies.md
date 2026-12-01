---
id: D-034
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Caller-owned stability of traversal predicate dependencies during a call and fresh values between executions"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-034 -- Keep traversal predicate dependencies stable for each call

## Context and Problem Statement

A structural traversal can evaluate admission in several native commands
and batches. A predicate expression can refer to a mutable captured value,
a contextual getter or a native function as well as the current row. If
those dependencies change during one answer, identical relevant inputs can
receive different admission decisions within that answer.

An immutable query description retains its selected expressions and options.
A read-only predicate list isolates that list; it does not deep-freeze the
objects and values referenced by its expressions. The conditional snapshot
wording in [D-001](D-001-mapping-metadata-ownership-and-lifetimes.md) warns
against treating a read-only wrapper as stable and requires a faithful value
contract if a snapshot is required. It leaves the concrete policy for these
traversal dependencies open. This record fixes that policy through an
explicit caller obligation and preserves current-context EF translation.

Dominic chose stable values for the duration of a call, without an automatic
snapshot. Independent calls use then-current values. The decision concerns
traversal admissibility; source population, output filtering and the host
database read view retain their own contracts.

## Decision Drivers

- Keep one call's traversal admission stable across its commands and batches.
- Use current captured/contextual values on separate completed executions.
- Distinguish immutable expression/list structure from mutable dependencies.
- Preserve ordinary EF translation and parameter handling.
- Avoid a second expression evaluator or an implicit object-graph snapshot.
- State caller responsibility without promising automatic volatility detection.
- Keep traversal admission separate from output-only predicates.

## Considered Options

- Caller-stable dependencies per call with fresh values between executions
- Automatically snapshot every predicate dependency at terminal execution
- Permit changing dependencies during a call with best-effort evaluation

## Decision Outcome

Chosen option: "Caller-stable dependencies per call with fresh values between executions", because
it gives a multi-step answer stable admissibility while preserving ordinary
current-value expression semantics without inventing a deep-copy or evaluation
subsystem.

The caller must keep every dependency that can affect traversal admissibility
stable from terminal invocation through completion, including internal
commands, batches, awaits and required cleanup. This covers captured variables
and referenced mutable objects, contextual getters and native function
behavior used by the predicate. For the same relevant row/reference and
inputs, admissibility must not change during that call. Different rows can
still have different admission results.

Graph retains the expression without automatically snapshotting its captured
state. Once a call has completed, the caller may change those values and
execute again. The next independent execution uses current values, including
when reusing the same query description. Query construction does not freeze
the first value, and a cached query plan does not establish a permanent
parameter binding.

### Consequences

- Good, because a single traversal has one stable admission rule without
  requiring Graph to clone arbitrary caller-owned state.
- Good, because reusing a description between completed calls preserves fresh
  values rather than retaining the first execution's parameter values.
- Good, because EF remains responsible for its normal translation and
  parameter pipeline rather than a parallel Graph evaluator.
- Bad, because the caller must coordinate mutations of captured/contextual
  state until each terminal has completed.
- Bad, because volatile getters or native functions can violate the obligation
  even when the predicate list and expression tree are read-only.
- Bad, because Graph does not promise to detect every such violation or return
  a specific failure when the caller changes a dependency during execution.

### Confirmation

The latest native suite passed 227 cases on the default MariaDB target and
908 in the four-target matrix, with a six-project Release build reporting
zero warnings/errors. Only three native test files changed; production/EF
source stayed unchanged. Earlier EF 151-case and core 56,589-case runs remain
retained baselines, not rerun here. The captured-value regression passed once
per engine on 10.11.19, 11.4.13, 11.8.9 and 12.3.3.

The actual control reuses one native reachability query description for
nodes 1 to 4 with `node.Key <= maximumAllowed`. The first awaited call keeps
the captured value at 3 and returns false. Only after completion is it set
to 4; the same description then returns true. Observed native node commands
contain the corresponding captured parameter as Int64 with value 3 or 4
for that call. The test also checks closed readers, zero host materialization
and the same host transaction. This confirms current captured scalar values
between those two completed executions without constructing a new query.

Run the control through the actual native admission test project:
`dotnet test --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests --configuration Release -- --filter-class "*GraphTraversalAdmissionTests"`.
Repeat with `DOKA_GRAPH_TEST_TARGET=all-mariadb` to reproduce the control on
each pinned MariaDB version. Expect the independently stated false/true results
and native parameter values. The executed scalar control does not establish
every captured object, contextual getter or native function profile.

Review the request/list ownership separately: copying an expression list
must not be described as copying its closure. An intentional mid-call
mutation is outside the stable-dependency contract; confirmation must not
invent an automatic snapshot, volatility exception or race-detection promise
for that case. Verify that existing core output-only predicates remain
output filters and cannot prune intermediate traversal nodes.

## Pros and Cons of the Options

### Caller-stable dependencies per call with fresh values between executions

- Good, because the application owns the state and can keep its relevant
  dependencies stable over the complete logical call.
- Good, because separate executions can observe updated values through
  ordinary EF evaluation while reusing the same immutable description.
- Bad, because callers must account for indirect dependencies, including
  mutable object members and contextual or native function behavior.

### Automatically snapshot every predicate dependency at terminal execution

- Good, because a complete faithful snapshot could isolate one call from
  later caller mutations without requiring that coordination.
- Bad, because arbitrary closures, getters and native functions do not share
  a general lossless snapshot contract.
- Bad, because evaluating or cloning them inside Graph would add an expression
  evaluator and ownership policy beyond ordinary EF translation, with risks
  to mapped value/converter semantics and observable getter behavior.

### Permit changing dependencies during a call with best-effort evaluation

- Good, because callers could mutate state without coordinating with an
  outstanding terminal.
- Bad, because candidate order and batch boundaries could then change which
  graph is traversed within one claimed answer.
- Bad, because a negative proof or path optimum would lack one stable
  admissibility basis across its steps.

## More Information

The stability obligation applies to `WhereTraversalNodes`,
`WhereTraversalEdges`, `WhereTraversalNodeData<TEntity>` and
`WhereTraversalEdgeData<TEntity>` and the traversal dependencies they retain.
The caller can change a captured value after constructing the query and
before starting its next terminal; that next call uses the value then
current. Once the terminal starts, keep all relevant dependencies stable
until it finishes. This includes asynchronous work between internal batches.

A read-only collection of expressions does not make a referenced closure
object read-only, make a context thread-safe or prevent a getter from reading
changing external state. The host's database read view is also a distinct
requirement: a transaction snapshot does not by itself establish stable
admissibility for every contextual getter or native function. Both obligations
must hold for the qualified operation.

Graph introduces no automatic closure clone, predicate snapshot manager,
Graph-owned EF funcletizer or general volatility detector. Ordinary EF
parameter extraction and provider translation continue to apply. This rule
does not authorize evaluating an untranslatable traversal predicate through
a compiled client callback. A caller-owned expression is retained at its
request/binding lifetime rather than promoted into model-wide constant state.

D-001's immutable-description and lifetime guidance remains separate from
the selected stability mechanism. Its conditional snapshot requirement is
not an unconditional deep-snapshot requirement. The accepted choice here is
caller-stable dependencies with fresh values between completed executions;
D-001's own decision history governs that separate technical choice and ownership rules.

Core `Func<T, bool>` output predicates remain output-only. They decide which
already discovered results are emitted; they do not become traversal
admission predicates and must not prune intermediate nodes or edges. The
delegate/expression representation alone does not change that semantic role.

### Re-evaluation Triggers

- A supported traversal API needs a different explicit dependency-binding policy.
- A qualified native route cannot preserve current values between completed calls.
- Actual tests reveal first-value retention or a cached closure across owners.
- A proposed automatic snapshot has a concrete lossless value/ownership contract
  and explicit approval to change this policy.
- A new output API risks treating output predicates as traversal admission.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: Dominic explicitly chose stable predicate dependencies through
  each call, no automatic snapshot and fresh current values between independent
  executions. The new captured-value execution confirmation remains pending.
- 2026-10-29: Confirmed reuse of the same reachability description with stable
  captured values 3 then 4 across two completed calls on all four MariaDB
  versions, including native parameter values. Status remains accepted;
  broader dependency combinations retain their own qualification needs.
- 2026-10-29: Reconfirmed the same captured-value control on all four engines
  in the expanded 213-case-per-engine native run, retaining the caller-stability
  policy and accepted status without a mid-call snapshot guarantee.
- 2026-10-29: Reconfirmed that control in the test-only 227-case-per-engine
  native expansion. Retained earlier EF/core evidence separately; the
  caller-stability policy and accepted status are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
- 2026-11-29: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: all ten test projects in default
  selection with no failures; the explicit Load, Comparison, Study and
  ContainerStartup lanes (117 native and 350 portable cases) with no failures;
  the native suite in six engine processes on MariaDB 10.11, 11.4, 11.8 and 12.3
  and MySQL 8.4 and 9.7 with no failures; all six portable targets with no
  failures; a JetBrains inspection run with no findings; and a package audit
  with no known vulnerable packages. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Wrote the reproduction commands for the Microsoft Testing Platform;
  the decision is unchanged.

### Implementation References

- [Traversal predicate APIs](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Structural.cs)
  retain typed expressions in immutable scope descriptions.
- [Structural request](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphStructuralRequest.cs)
  copies predicate lists; list isolation does not deep-freeze referenced state.
- [Native EF source composition](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphSourceQuery.cs)
  and [native projection expressions](../../src/Doka.EntityFrameworkCore.Graph.MySql/Traversal/MySqlGraphEdgeRowProjection.cs)
  preserve the existing native translation boundary.
- [Native admission controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs)
  contain the executed reusable-description captured-value regression and
  its native parameter assertions on the four selected engines.
- [Core structural traversal](../../src/Doka.Graph/Traversal/GraphTraversal.cs)
  keeps its `Func` output predicates separate from source admission.
- [Contract guide](../limitations.md) states the caller rule;
  [D-030](D-030-native-structural-reads-and-host-view-ownership.md) retains the
  ordinary EF and host-view boundary, and D-001 above explains ownership.

### Sources

- No external sources; repository evidence only.
