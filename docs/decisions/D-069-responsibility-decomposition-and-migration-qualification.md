---
id: D-069
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Internal responsibility decomposition and complete EF migration qualification"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-069 -- Responsibility decomposition and migration qualification

## Context and Problem Statement

Package and feature boundaries alone do not establish internal maintainability.
Large lexical scopes can mix rule derivation, metadata binding, native command
construction, protection acquisition and resource publication. Moving that same
scope into another file does not isolate its responsibilities.

Graph already contributes indexes, constraints and optional private storage to
the EF model. Snapshot parity and initial generated-operation execution do not
qualify populated migration chains or optional SafeMigrations composition.

## Decision Drivers

- Explicit rule ownership and locally understandable changes.
- Stable semantics, native locking, cancellation and resource transfer.
- No additional per-operation object pipeline merely to shorten source files.
- Real EF tooling, generated source, migration history and existing data.
- Optional integrations remain outside shipping package dependencies.
- Qualification reports distinguish available tests from actual executed targets.

## Considered Options

- Keep the large scopes and initial schema tests
- Split files mechanically and emulate migration operations
- Decompose responsibilities and qualify generated migrations

## Decision Outcome

Chosen option: "Decompose responsibilities and qualify generated migrations",
because it addresses change coupling and tooling compatibility at their actual
boundaries.

Source-size inventories identify review candidates, not arbitrary correctness or
performance thresholds. Retaining a long closed grammar or state machine needs
a concrete explanation of the state, ordering or algorithm invariant it owns.
Extracted functions retain explicit inputs and the original allocation,
exception-cleanup, command and publication contracts. Topic partials improve
navigation only after responsibilities have been identified.

Ordinary migration qualification uses the actual provider scaffolder, complete
generated C# compilation and `IMigrator`. The separate optional SafeMigrations
suite consumes the same semantic harness and published adapter registrations.
Both suites reuse existing container ownership and compiler infrastructure.

### Consequences

- Good, because rule ownership and execution phases become independently legible.
- Good, because migration compatibility is tested through consumer entry points.
- Good, because no new optional dependency reaches Graph users.
- Bad, because migration source compilation adds explicit qualification work.
- Bad, because each test executable owns its own native fixture lifetimes; host
  capacity planning must include their aggregate resource ceilings.

### Confirmation

- Reconcile every baseline size candidate with its actual responsibility and
  disposition; file movement alone does not close a finding.
- Build the complete .NET 10 solution and check affected behavior, literal/SQL
  contracts, callbacks, resource ownership and IDE inspections.
- Execute populated upgrade, downgrade, reapply, retirement and unchanged
  rescaffolding scenarios against actual native catalogs and migration history.
- Exercise both optional registration orders, replay, drift and script contracts.
- Keep unexecuted native targets and external driver defects visible. Runtime evidence is the TRX results of the CI and release runs, not a blanket compatibility claim.

## Pros and Cons of the Options

### Keep the large scopes and initial schema tests

- Good, because no extraction changes execution or ownership boundaries.
- Bad, because mixed responsibility and migration-chain gaps remain unresolved.

### Split files mechanically and emulate migration operations

- Good, because individual files become smaller.
- Bad, because change coupling and true EF tooling compatibility remain untested.

### Decompose responsibilities and qualify generated migrations

- Good, because helpers own coherent rules and actual consumer flows are tested.
- Bad, because extraction requires checking implicit captures and transfer timing.

## More Information

Graph remains an EF extension. This decision does not introduce a Graph database
provider, a migration executor in product code, an automatic backfill, a new
public API, or a mandatory SafeMigrations dependency.

### Re-evaluation Triggers

- A new mapping feature changes snapshot, constraint or private-schema ownership.
- An extracted helper requires new mutable state or per-operation allocations.
- A qualified adapter changes its runtime or design-time composition contract.

### Decision History

- 2026-11-09: Decision recorded with status proposed.
- 2026-11-09: The decision-maker authorized correction of the identified
  modularity and migration-qualification gaps and approved four test-only
  SafeMigrations 10.7.0 adapter dependencies. Formal ADR acceptance remains pending.
- 2026-11-09: The decision-maker selected explicit host parent-key preparation
  for ordinary SQLite upgrades and keeping the two SafeMigrations adapter
  findings open. Actual staged upgrades passed; ordinary SQLite cyclic private
  table retirement remains unqualified. This does not authorize a replacement
  migration executor or accept this proposed ADR.
- 2026-11-09: The decision-maker separately selected keeping the ordinary
  SQLite cyclic-table retirement generation boundary open. The positive
  lifecycle cases remain failing; no replacement retirement path was authorized.

- 2026-11-19: Aligned option names and repository-source wording with the profile; restored the
  recorded November 9 creation entry from repository history and documented the existing November 10
  qualification text. Formal acceptance remains pending.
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

The November 10 maintenance qualification uses the separately approved Doka
10.6.5 and test-only SafeMigrations 10.7.1 packages. Ordinary noncyclic SQLite
lifecycles and populated cyclic retirement through the optional adapter retain
positive assertions. Precise ordinary-EF and pinned Connector rejection controls
are not counted as successful unsupported operations. The full MySQL optional
matrix exposed a separate native CHECK-display comparison defect; its genuine
success cases remain required. This maintenance does not accept this ADR or
authorize a copied migration executor or a driver-major upgrade.

- [Architecture responsibilities](../architecture.md).
- [Migration ownership and qualification](../guides/migrations.md).
- [Ordinary migration suite](../../tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests).
- [Optional integration suite](../../tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests).

### Sources

- No external sources; repository evidence only.
