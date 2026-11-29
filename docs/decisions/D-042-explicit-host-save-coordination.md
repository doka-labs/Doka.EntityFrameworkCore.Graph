---
id: D-042
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Technical binding of optional coordinated Host saves and native proof verification"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-042 -- Coordinate explicit Host saves through one proof owner

## Context and Problem Statement

Optional complete Host read proofs require actual writer coordination, including dependency changes
before the first graph access. Mapping version and incarnation properties identifies their owners;
it does not define how the Host generates new values or establish a protected database baseline.
The save boundary must combine existing entry admission, native protection, output capture and
post-save verification without replacing the Host's unit of work.

## Decision Drivers

- Preserve optional integration and the ordinary unselected EF save path.
- Keep stamp generation with its declared Host or private owner.
- Share one native baseline and verified-progress ledger across controlled saves and graph operations.
- Validate persisted effects rather than treating a callback, affected-row count or changed token as proof.
- Preserve the original failure and ordered cleanup while the native protection remains held.

## Considered Options

- Require a universal SaveChanges override and Graph-owned transactions
- Offer one explicit asynchronous Host-save adapter over the existing proof pipeline
- Infer proof progress after an arbitrary completed SaveChanges call

## Decision Outcome

Chosen option: "Offer one explicit asynchronous Host-save adapter over the existing proof pipeline",
because the Host retains its save boundary while shared proof components retain their authority.
The implementation candidate is one explicit asynchronous adapter:
`SaveGraphHostChangesAsync(DbContext, Func<CancellationToken, Task<int>>, CancellationToken)`.
The delegate invokes the actual Host save once; the adapter returns its result. The exact API spelling
is a reviewable technical proposal under the accepted optional coordination contract.

The shared coordinator discovers selected writes from the model-wide proof index before graph access.
It freezes old/current domains, known proposed values and indispensable generated-output slots,
then uses the existing admission and capture pipeline over EF's actual entries and batches.
It does not construct a replacement EF save list.

Relevant proof saves require a compatible, already bound Host native transaction before effects.
Graph does not begin, commit or retry that transaction. Empty or unrelated selected write sets forward
the Host delegate normally. A transaction created later cannot retrospectively establish authority.

For mapped Host components, the Host prepares version/incarnation progression. Graph verifies
persisted values, actual selected effects, required advancement and lifetime invariants. It does not
infer numeric incrementing or substitute its own generator. Suitable opaque, converted and explicitly
qualified generated values remain within the contract.

The existing connection authority owns the finite baseline/progress ledger. Identity uses complete
native proof-owner tuples and qualified native comparison, so aliases cannot create a new baseline.
The baseline remains immutable; verified progress advances only after postconditions succeed.
Failure restores or invalidates touched progress and follows the existing cleanup boundary.

### Consequences

- Good, because enabled Host writers share real admission, protection and capture responsibilities.
- Good, because unrelated saves retain normal Host behavior without a mandatory override.
- Bad, because enabled integrations must declare and qualify their complete writer/lifetime strategy.
- Bad, because unknown transaction history cannot be repaired by attaching after effects.

### Confirmation

Verify the first relevant save before graph access, empty forwarding, old/new dependency domains,
native aliases, two controlled saves with one immutable baseline, missing advancement, suppressed
saves, generated outputs, callback failures and rollback. Qualify private/hybrid ownership, lifecycle,
derived maintenance and NestedSet coexistence through the same producer before claiming completion.
Source implementation or a passed metadata test alone does not satisfy these gates.

## Pros and Cons of the Options

### Require a universal SaveChanges override and Graph-owned transactions

- Good, because one mandatory entry point can coordinate a deliberately global application.
- Bad, because mandatory integration and transaction ownership change the accepted optional contract.

### Offer one explicit asynchronous Host-save adapter over the existing proof pipeline

- Good, because the Host chooses the boundary while shared components retain their responsibilities.
- Bad, because each enabled writer route needs demonstrated participation and native qualification.

### Infer proof progress after an arbitrary completed SaveChanges call

- Good, because it requires less explicit coordination at the call site.
- Bad, because later observation cannot establish the missing baseline, writer completeness or history.

## More Information

This candidate consumes the finite mapping described in [D-041](D-041-finite-host-read-proof-coverage.md).
It does not replace the accepted explicit UsingHost mutation and lifecycle operations.

### Re-evaluation Triggers

- A required Host producer cannot expose its real proposed or generated values at the qualified boundary.
- Native tests expose baseline reminting, alias splitting, missing writer coverage or unverified effects.
- A proposed change requires mandatory integration, automatic commits or weaker lifetime guarantees.

### Decision History

- 2026-10-31: Decision recorded with status proposed.
- 2026-10-31: Record the implementation candidate; native execution and API review remain required.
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

- [Model-wide proof index](../../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostProofModelIndex.cs).
- [Save admission and capture plan](../../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostProofSavePlan.cs).
- [Native connection authority](../../src/Doka.EntityFrameworkCore.Graph.MySql/Proofs/MySqlGraphHostProofAuthority.cs).

### Sources

- No external sources; repository evidence only.
