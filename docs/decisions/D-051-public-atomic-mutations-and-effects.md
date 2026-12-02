---
id: D-051
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Public mutation composition, typed inputs, scoped effects, versions and Host lifecycle"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-051 -- Share native mutation ownership across the public writer families

## Context and Problem Statement

The existing local edge writer does not supply typed updates, independent generated
creation, bulk sources, node/instance lifecycle or atomic groups with exact net
effects. Adding separate transaction and proof pipelines for each facade would
duplicate protection, rollback, admission and identity rules. SCIM additionally
needs membership changes and Host-owned representation revisions and journal
entries to succeed or roll back together.

## Decision Drivers

- Existing Host connection, transaction, proof and adjacency owners stay authoritative.
- Atomic groups share protection, rollback disposition and one effective execution budget.
- Input getters, enumeration and mapped native identity generation retain explicit ownership.
- Exact net reachability differs from direct per-operation changes.
- Requested effects remain native relations rather than implicit complete client buffers.
- Host lifecycle, entity tracking, save, journal delivery and commit remain explicit.

## Considered Options

- Give every facade its own transaction and native writer
- Compose existing native mutation units under one real scoped boundary
- Implement bulk and grouped calls as independently committed public single calls

## Decision Outcome

Chosen option: "Compose existing native mutation units under one real scoped boundary",
because the same native protections and postconditions must govern single, bulk,
Host callback and grouped operations.

Immutable typed descriptions retain the complete binding and claimed data. Omitted
data remains distinct from explicit null. Ensure checks existing claims without
silently replacing data. Update and replacement are explicit operations. Independent
creation uses actual mapped native generation and returns the observed typed edge
reference; generated keys are not inferred from endpoint lookup or row ordering.

Bulk inputs accept finite synchronous, asynchronous and qualified EF query sources.
Capture is once per attempt with bounded buffers and native staging. Small complete
inputs can use the direct path; crossing the internal buffer size spills to staging
without becoming a public maximum input size. An ordinary execution does not
implicitly retain all generated references. Explicit correlated output uses a
scoped native relation and the caller's actual correlation values.

An atomic group loans its actual execution and mutation frame to serialized child
operations. The actual protection owner is transferred before asynchronous
acquisition can fail, so compensation retains the required locks and evidence.
No ambient global context or second Host transaction is introduced. A caught child
failure can continue only after the qualified boundary establishes its disposition.

Before effects, that frame closes the finite model footprint needed by controlled
Host saves, including feature-only definitions without private proofs or adjacency.
The frame owns each exact binding once. A save's primary binding defines its outer
frame; sibling definitions are borrowed from the already admitted set. Equivalent
fresh bindings cannot replace those owners, and a child cannot admit another
definition after protection or effects. This preserves multi-definition Host
validation without duplicate rentals or a second binding-adoption mechanism.

Direct effects retain their operation index and original edge identity. Exact
reachability effects compare native initial and final relations, independently of
the number of child operations. Source/target output filters do not prune traversal.
Effects support native filtering, projection, counts and bounded batches inside the
handing callback. Owned materialized copies can survive; abandoned readers are
closed before the boundary can complete. Unrequested effect capture adds no closure
or generated-reference collection to ordinary operations.

Node and instance operations respect mapped ownership. Restrict and explicit detach
remain distinct. Clearing relationships preserves instance and nodes. Ending an
instance requires an actual ending Host/Graph lifetime; a permanently fixed instance
without such an owner cannot be ended by inventing a hidden tombstone registry.
Host callbacks explicitly change and save their authoritative data. Graph does not
implicitly delete Host resources, refresh tracked entities or accept tracker state.

Public version tokens bind role, complete definition/store/instance, actual native
owner address, version and incarnation. Tokens expose their typed logical address
and export owned closed scalar data. Import composes keys through the configured
mapping without arbitrary CLR deserialization or a live database lookup. Current
native comparisons and protected incarnation checks remain authoritative. A failed
version precondition also rejects a would-be no-op. Mapped Host versions need an
actual observed successor on change; Graph does not guess a counter expression.

Explicit private-proof initialization handles existing actual owners under its
dedicated maintenance boundary. It does not mint adjacency coverage, adopt an
unrelated proof row or weaken ordinary Host-save admission. Current readback after
the protection boundary is sealed validates the genuine current scope instead of
attempting another initial observation.

### Consequences

- Good, because new public mutation families reuse the same native semantic and rollback owners.
- Good, because optional effects, data and generated-reference results are explicitly requested.
- Good, because the SCIM Host can save its journal and revisions in the actual membership boundary.
- Bad, because lifecycle and dependency changes can require broader native protections.
- Bad, because installed result staging and exact initial/final reachability have real IO and storage costs.
- Bad, because reference paths can still execute row-wise native mutations; staging alone proves no throughput gain.
- Bad, because native generation, mapped proof successors and rollback recovery require per-profile qualification.

### Confirmation

Execute the public consumer assembly without friend access for plain/typed
operations, all three input source forms, named/generated creation, correlation,
replacements, data omission/null, source failures, stale/no-op/ABA tokens and
node/instance ownership. Verify native direct-effect predicates and exact net
delta filters/projections, expired handing scopes, abandoned readers, caught
child failures and actual Host-save rollback. Verify native CI aliases and
complete composite, converted and binary identities. The SCIM consumer must
preserve alternative paths, directness precedence, cycles, tenant/source
isolation and atomic representation/journal fanout. Run affected single-writer,
Host-save, maintenance, retained-generation and compiled-model regressions.
Actual results are the TRX results of the CI and release runs, separate from
design intent.

## Pros and Cons of the Options

### Give every facade its own transaction and native writer

- Good, because an individual facade can be implemented in isolation.
- Bad, because duplicated protection, version and compensation rules can drift.
- Bad, because independent writers cannot establish one shared group outcome.

### Compose existing native mutation units under one real scoped boundary

- Good, because each responsibility retains one owner and all facades consume it.
- Good, because Host business writes can share the real rollback boundary.
- Bad, because loaned frames and handed native readers require precise lifetime checks.

### Implement bulk and grouped calls as independently committed public single calls

- Good, because it reuses existing public terminals directly.
- Bad, because a later failure leaves partial writes and cannot implement the accepted atomic contract.
- Bad, because summing operation effects does not yield an exact beginning-to-end reachability delta.

## More Information

This composition implements existing D-003, D-035, D-037, D-042, D-043, D-044,
D-047 and D-049 boundaries. Temporal and cost mutation binding consumes the same
boundary as described in proposed D-052 and D-053; structural effects do not
implicitly choose a temporal view.

### Re-evaluation Triggers

- A qualified provider changes native savepoint, generation or current-read behavior.
- Representative footprint measurements justify a different capture or generated-key producer.
- A new Host lifecycle mapping cannot provide a genuine complete ending/incarnation witness.

### Decision History

- 2026-11-01: Decision recorded with status proposed.
- 2026-11-03: Corrected finite Host-save closure to include feature-only
  definitions and preserve the exact frame-owned binding instances.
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

- [Public groups](../../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationWriter.Groups.cs) and
  [capture descriptions](../../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationCapture.cs).
- [Scoped effects](../../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphMutationEffects.cs).
- Public version values for [nodes](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphNodeVersion.cs),
  [edges](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphEdgeVersion.cs) and
  [instances](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphInstanceVersion.cs).
- [Native mutation implementation](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations).
- [External public mutation acceptance](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicMutationContractTests.cs).
- [SCIM Host integration](../../samples/Doka.Graph.Scim.Consumer/ScimMembershipService.cs).
- [Finite Host-save binding ownership](../../src/Doka.EntityFrameworkCore.Graph.MySql/Proofs/MySqlGraphHostSaveCoordinator.cs).
- [Multi-definition save and rollback acceptance](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphDerivedReadEligibilityTests.HostSave.cs).

### Sources

- No external sources; repository evidence only.
