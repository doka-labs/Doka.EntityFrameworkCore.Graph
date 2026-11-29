---
id: D-067
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Explicit cancellation and exactly two cost-selector naming exceptions"
supersedes: []
superseded-by: []
amends: [D-017]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-067 -- Explicit cancellation and two cost-selector naming exceptions

## Context and Problem Statement

Recommended analysis originally exposed twenty-seven intentional public API
exceptions. Earlier approvals retained seven Core exceptions and twenty EF
exceptions. A later explicit user decision on 2026-11-04 replaces that design:
retain exactly the two CA1720 cost-selector exceptions and remove the remaining
twenty-five CA1000, CA1822 and RS0026 suppressions through API design.

This is an unpublished API. Its typed identity, explicit omission, UTC conversion
and graph behavior remain requirements; their original factory ownership and
optional cancellation arguments are not retained compatibility constraints.
The amendment does not accept any unrelated proposed architecture decision.

## Decision Drivers

- Preserve complete typed identities and their qualified equality semantics.
- Distinguish omitted mutation input from an explicitly supplied null.
- Require callers to choose the cancellation lifetime of controlled operations.
- Keep overload selection unambiguous without forwarding-only API layers.
- Keep only the two naming exceptions explicitly retained by the decision-maker.

## Considered Options

- Redesign factories and overloads, require cancellation, and retain two cost-selector naming exceptions
- Redesign factories and overloads but retain optional controlled cancellation (`= default`)
- Retain all twenty-seven previously approved member-level exceptions
- Disable the affected analysis rules globally

## Decision Outcome

Chosen option: "Redesign factories and overloads, require cancellation, and retain two cost-selector naming exceptions",
because explicit token ownership and the redesigned API preserve the required behavior
while removing all exceptions except the two naming decisions expressly retained by the user.
The later explicit user decision authorizes this amendment. The only retained
exceptions are these exact public members:

| Rule | Exact public member | Reason |
| --- | --- | --- |
| CA1720 | `GraphCosts.Int64` | The selector explicitly names the exact long cost domain. |
| CA1720 | `GraphCosts.Decimal` | The selector explicitly names the exact decimal cost domain. |

Generic static factories move to appropriate nongeneric owners while their
results remain fully typed. Stateless offset conversion uses a static owner;
instance date-time conversion still applies the configured interpretation.
Distinct dependency and duration forms use distinct operation names where
necessary. Every Graph-owned cancellation declaration is required, including
framework overrides and interface implementations. A call bound to an external
framework base type or interface still follows that external declaration's
optional-argument contract; Graph does not redefine those external APIs.

Every call supplies its owned operation token. A caller with no cancelable
request lifetime deliberately supplies `CancellationToken.None`; the library
does not invent an ambient cancellation signal or a hidden time limit.

### Internal work and mandatory cleanup amendment

The decision-maker extended the cancellation contract on 2026-11-04 to owned
internal asynchronous methods, local functions and callback contracts. Ordinary
work accepts a required token and consumes or forwards that actual token.
Optional defaults and dummy token parameters do not satisfy the contract.

Intentionally uninterruptible cleanup has no token parameter. Recovery,
resource release and mandatory completion/adoption of already-started work
must remain safe after forward cancellation. Native APIs can explicitly receive
`CancellationToken.None` within that cleanup responsibility. Cancellation cannot
skip acquisition ownership or rejection disposal, abandon an already-running
task, or replace a primary native failure before the owned work settles.
Normal forward execution remains cancelable; a name such as `Complete` or
`Close` is not sufficient evidence of a cleanup-only responsibility.

Framework-mandated signatures remain unchanged. Their owned execution consumes
the token supplied at the corresponding operation or framework boundary. A
framework callback with no cancelable owner makes an explicit `None` choice
when invoking ordinary helpers. This does not permit silently replacing the
normal caller's token or making cleanup cancelable merely to carry a parameter.

### Consequences

- Good, because the compiler requires an explicit cancellation decision.
- Good, because typed values and equality remain available without generic static-factory suppressions.
- Good, because distinct operations communicate their meaning without literal-overload ambiguity.
- Bad, because existing unpublished callers must adopt the renamed owners and explicit tokens.
- Bad, because the two exact cost selectors still intentionally differ from naming-rule advice.

### Confirmation

The strict .NET 10 solution build must retain Recommended analysis and report
zero warnings and errors. A suppression audit must find only the two approved
CA1720 members among the original twenty-seven exceptions. Reflection/compiler
controls must prove the typed factories and required controlled cancellation,
including rejection of missing tokens and the distinct dependency/duration
forms. Functional controls must retain equality, omission versus explicit null,
UTC interpretation, mutation identity, persistence and ownership semantics.

These are confirmation requirements for the amended API. Historical results for
the former signatures do not qualify the new signatures. Current execution
evidence is the TRX results of the CI and release runs.

## Pros and Cons of the Options

### Redesign factories and overloads, require cancellation, and retain two cost-selector naming exceptions

- Good, because public design satisfies the affected rules while retaining graph behavior.
- Good, because callers own cancellation and distinct operation forms are explicit.
- Bad, because every affected caller must migrate before the strict build can pass.

### Redesign factories and overloads but retain optional controlled cancellation (`= default`)

- Good, because callers could keep fewer arguments while adopting the other API changes.
- Bad, because omitted tokens leave operation-lifetime ownership implicit and conflict
  with the decision-maker's explicit required-token contract.

Keeping `CancellationToken cancellationToken = default` would let callers omit
an operation lifetime and would reduce argument changes in existing callers.
It would also leave cancellation ownership implicit. The decision-maker
explicitly rejected that tradeoff and requires an explicit token at every
controlled call. `CancellationToken.None` remains the deliberate choice for
an uncancelable operation; external framework declarations keep their own
contracts as described above. This is the recorded reason for the chosen
Graph contract, without changing the policy of another repository.

### Retain all twenty-seven previously approved member-level exceptions

- Good, because existing unpublished call sites would retain their original spelling.
- Bad, because it conflicts with the later explicit decision to remove twenty-five exceptions.
- Bad, because omitted tokens and the known literal duration ambiguity remain permitted.

### Disable the affected analysis rules globally

- Good, because no individual declaration would need an exception.
- Bad, because unrelated new violations would become invisible and exceed the approved scope.

## More Information

`GraphReference.CreateComparer<TGraphKey>`,
`NodeReference.CreateComparer<TGraphKey,TNodeKey>`,
`EdgeReference.CreateComparer<TGraphKey,TNodeKey,TEdgeKey>` and
`SimpleEdgeKey.CreateComparer<TNodeKey>` own the typed comparer factories.
`GraphValue.Omitted<T>()` and `GraphValue.Specified<T>(value)` construct the same
typed presence values. The edge comparer requires all three type arguments
because its node key occurs only in the result type.

`GraphTimePolicy.ToUtc(DateTimeOffset)` is static;
`policy.ToUtc(DateTime)` remains instance-bound and converter-sensitive.

`GraphKey.Components<TKey,TParts>(split, compose)` owns the EF component factory.
`FixedDependency<TEntity>(entityTypeName)` selects a fixed proof dependency;
`Dependency<TEntity>(projection, entityTypeName)` selects a scalar domain;
`DependencyComponents<TEntity,TParts>(shape, projection, entityTypeName)` selects
an explicitly composed domain. These mapping names do not perform graph-data IO.

Duration mutation uses `ReplaceAsync(duration, cancellationToken)` for a constant
and `ReplaceProfileAsync(profile, cancellationToken)` for a duration profile.
Maintenance retains `ValidateAsync` and `PlanRebuildAsync` with required explicit
cancellation. Adding another factory, overload or suppression requires its own
review; this record is not advance approval for another exception.

### Re-evaluation Triggers

- An analyzer update no longer reports one of the two retained cost-selector names.
- A public API proposal changes factory ownership, cancellation or operation selection.
- Another declaration requires a suppression or changes a framework-bound invocation contract.

### Decision History

- 2026-11-04: Decision recorded with status proposed.
- 2026-11-04: The user explicitly approved seven Core public API exceptions.
- 2026-11-04: The user separately approved twenty EF declarations: one CA1000, two CA1720 and seventeen RS0026. These approvals did not accept other proposed records.
- 2026-11-04: Six compiler overload controls for the former API passed in the complete 1,401-case common suite. This is historical evidence for those signatures only.
- 2026-11-04: The user explicitly replaced the earlier exception policy: retain only the two CA1720 cost-selector exceptions and remove the other twenty-five through API redesign and mandatory controlled cancellation. This record remains accepted on that explicit authority; unrelated records keep their existing status.
- 2026-11-04: Status changed from proposed to accepted.
- 2026-11-04: The amended seventeen-project solution builds without warnings or errors. The complete Core and common EF suites pass; targeted native and public consumer evidence and its limits are recorded in the coverage ledger. SQL input normalization recognizes the relocated factories without retaining a legacy compatibility branch.
- 2026-11-04: Documented optional controlled cancellation as a considered and explicitly rejected alternative. The existing decision-maker approval, required-token outcome and accepted status remain unchanged.
- 2026-11-04: The decision-maker required explicit cancellation for owned internal asynchronous work and deliberately tokenless, uninterruptible cleanup. The amendment preserves safe resource adoption, terminal-task draining and external framework signatures; no unrelated proposed ADR is accepted.

- 2026-11-08: Completed the MADR option comparison and normalized the recording/acceptance
  history from the existing explicit November 4 approval. Reverified the analyzer and
  optional-parameter primary sources; no new decision or approval is introduced.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Core public API baseline](../../src/Doka.Graph/PublicAPI.Unshipped.txt).
- [EF public API baseline](../../src/Doka.EntityFrameworkCore.Graph/PublicAPI.Unshipped.txt).
- Public behavior inventory.
- [Required cancellation compiler controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Compiler/GraphRequiredCancellationCompilationTests.cs).
- [Input-layout regression controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mutations/GraphMutationInputBatchTests.cs).
- [Project and testing baseline](D-017-project-and-testing-baseline.md).

### Sources

- [CA1000](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca1000) (primary source; retrieved 2026-11-08)
- [CA1720](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca1720) (primary source; retrieved 2026-11-08)
- [CA1822](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca1822) (primary source; retrieved 2026-11-08)
- [Roslyn optional-parameter guidance](https://github.com/dotnet/roslyn/blob/main/docs/Adding%20Optional%20Parameters%20in%20Public%20API.md) (primary source; retrieved 2026-11-08)
