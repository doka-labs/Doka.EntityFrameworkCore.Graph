---
id: D-014
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Initial .NET runtime target and EF Core major support line, separate from provider and engine qualification"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-014 -- Start with one .NET 10 and EF Core 10 support line

## Context and Problem Statement

Domain calendar coordination is complete with
[D-013](D-013-recurrence-end-bounds.md). .NET 10 with EF Core 10 is
established as the binding independent product baseline. A consumer's
version or a compilation probe does not automatically define this
product commitment.

The graph core remains independent of EF. The shared EF integration
and its provider adapters need a matching EF Core line. The already
agreed shared MySQL/MariaDB integration through Doka, MariaDB as the
primary case, and secondary SQL Server support remain binding. Framework
selection determines neither an engine minimum nor an already proven
operation combination.

The first draft offered an additional version 8 line as an alternative.
The user clarifies: the required Doka provider exists only starting with
.NET 10; no older baseline is an option for this project. B was therefore
no suitable alternative under the project requirements. It remains
visible as a historically considered and rejected option, rather than
an open backport offer.

## Decision Drivers

- An explicit independent framework/EF major commitment instead of implicit adoption from probes.
- Account for current vendor support and EF Core prerequisites.
- Preserve existing provider priorities and shared Doka integration.
- Maintain shared graph rules centrally and limit version-specific integration.
- Preserve the binding .NET 10/Doka baseline; introduce neither an older line nor provider replacement as a fallback.
- Create no EF dependency in the graph core solely through a shared runtime baseline.
- Do not present version selection as a measured performance or memory benefit.

## Considered Options

- A: Use .NET 10 and EF Core 10 as the sole initial support line
- B: Support .NET 8 with EF Core 8 alongside the .NET 10 and EF Core 10 line

## Decision Outcome

Chosen option: "A: Use .NET 10 and EF Core 10 as the sole initial support line", because
the required Doka integration and explicit user determination establish
the .NET 10 baseline. The stable LTS line fits this; its vendor support
provides additional context, rather than replacing this already
restrictive project requirement.

The user explicitly accepted A and clarified the .NET 10 baseline as
the only eligible foundation. The product baseline specifies:

- Graph core and extensions use net10.0 as the runtime/TFM baseline.
- EF integration and its adapters are qualified for EF Core 10.x.
  This gives the graph core no EF dependency.
- Suitable concrete SDK/package versions, dependency ranges, and
  engine/operation combinations are determined from current version
  evidence and technical qualification, rather than this major alone.
- Further framework/EF major lines are not automatically promised.
  Their inclusion requires explicit assessment with appropriate provider
  and contract evidence.

### Consequences

- Good, because a clearly identified runtime/EF baseline exists for mapping, execution, and provider qualification.
- Good, because shared graph semantics can be developed without preemptive integration of multiple EF major lines.
- Good, because the EF-free core and provider boundaries remain separate despite the shared runtime baseline.
- Bad, because applications on .NET 8 or with EF Core 8/9 do not receive this initial Graph EF line as a supported integration.
- Bad, because older hosts thereby receive no Graph line of their own; a later newer major is likewise not automatically qualified.

### Confirmation

The current primary-source review confirms vendor status and framework
prerequisites; it is no Graph runtime evidence. Documentation checks cover
acceptance of D-013, this record's accepted status, independent target
selection, and the limits of claims stated below. The following implementation
acceptance tests apply. Each row identifies a separate test with exactly one
Arrange/Act/Assert sequence.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| FB-001 | Graph core with the accepted runtime baseline and without EF use. | Check target metadata and the resolved dependency graph. | net10.0 target; no EF Core dependency in the core. |
| FB-002 | Shared EF integration and a qualified adapter of the version 10 line. | Execute mapping, query, and mutation contracts on this combination. | Accepted Graph semantics and ordinary EF integration fulfilled; a compiler-only run is insufficient. |
| FB-003 | A host requires .NET 8 or EF Core 8/9 integration; each a separate case. | Compare the promised support scope. | No claimed support for this combination, no implicit provider switch, and no backport commission inferred from this request. |
| FB-004 | MySQL adapter of the version 10 line for a promised MariaDB or MySQL combination; each a separate case. | Execute qualified operation cases. | Both engines remain under the agreed shared Doka integration; EF major selection replaces no engine-specific evidence. |
| FB-005 | A newer runtime/EF major is available or a net10.0 artifact can be loaded there. | Check Graph's own support matrix and evidence. | Loading or vendor version alone counts as no automatic Graph qualification; no new runtime block introduced solely because of an unknown major. |
| FB-006 | Implementation planning with package/vendor versions changed in the meantime. | Perform the mandatory pre-plan and version comparison. | Current concrete versions and conflicts documented; no frozen probe pin and no implicit change of the accepted major line. |

## Pros and Cons of the Options

### A: Use .NET 10 and EF Core 10 as the sole initial support line

- Good, because a stable shared long-term baseline is established for the initial integration.
- Good, because only one EF major integration initially requires contractual qualification.
- Bad, because existing older applications may first need to migrate.
- Bad, because a later additional major line is not already covered by this choice.

### B: Support .NET 8 with EF Core 8 alongside the .NET 10 and EF Core 10 line

This alternative considered in the first draft is not permitted under
the binding Doka/user baseline. Its theoretical properties establish
neither another product option nor a commission.

- Good, because specifically needed .NET 8/EF 8 applications would receive an explicit integration line.
- Good, because applicable consumers would not first need to move to the version 10 line.
- Bad, because EF integration and provider compatibility would also need independent proof for the older major.
- Bad, because the required older Doka line does not exist and a backport or provider switch would change the established baseline.
- Bad, because Microsoft's support for the version 8 line ends on November 10, 2026, and its continued maintenance cannot be inferred from vendor support.

## More Information

#### 1. Verified vendor status and limits of claims

Checked against primary sources on October 29, 2026:

- Microsoft lists .NET 10 as stable LTS with support ending November 14,
  2028. .NET 8 and .NET 9 end on November 10, 2026 under the same policy.
  .NET 11 RC3 is in the Go-live prerelease table, rather than the stable
  release table.
- EF Core 10 requires the .NET 10 SDK and .NET 10 runtime. EF Core 8 and 9
  both target .NET 8; their support ends November 10, 2026. EF9 is
  therefore not automatically an exclusively .NET 9 line.
- The EF release page names November 10, 2028 for EF 10, while the .NET
  policy names November 14, 2028 for .NET 10. This source discrepancy
  is not reinterpreted as one shared exact date. Both list the version
  10 line through November 2028.

Concrete sources and retrieval dates appear under Sources. Vendor
status replaces neither Graph's own support duration nor provider
qualification. A Go-live prerelease is not described as a stable release.
The current decision requires neither waiting for a future major nor
promising it in advance.

#### 2. Maintainability, providers, and footprint

Even under B, shared Graph semantics would belong in the same responsible
foundation. Multiple targets justify no separately maintained copies of
graph algorithms. Version-specific EF contracts and matching adapters
would require separate explicit qualification; a second TFM entry does
not provide that proof.

In particular, an EF 10 provider integration provides no automatic EF8
evidence. The established shared Doka integration for MySQL and MariaDB
cannot fulfill B with an existing older Doka line: the user confirms
that it does not exist. A backport or implicit switch to another provider
is no part of this commission.

A applies because of the explicit user decision and binding Doka
baseline. No evidence measured here shows that a single target makes
the graph algorithm faster or reduces its RAM use. Performance and
memory behavior remain separate functional or diagnostic qualification
work without hardware/load-dependent automatic performance gates.

#### 3. Further support work and delivery boundary

This record selects only the initial framework/EF major line. Concrete
package minimums and pins, engine versions, operation options, and
secondary SQL Server limits remain subject to separate qualification.
MariaDB remains primary; SQL Server does not constrain the other
providers.

This record's primary-source review does not replace a formal pre-plan.
Implementation plans need structured inventory and current external
version evidence. Changes from the accepted major baseline remain
visible and do not silently change the commitment. Concrete initial
package selection is covered by
[D-017](D-017-project-and-testing-baseline.md).

Acceptance of this product baseline alone creates no projects, installs
no packages, and begins no implementation. Release, publication, our own
package version numbers, and workflows/CI remain deferred as agreed.

### Re-evaluation Triggers

- A newer runtime/EF major is to be included explicitly; an older request alone reopens no already rejected product line.
- A promised provider combination cannot be qualified on the selected baseline.
- Microsoft or a required provider changes relevant prerequisites or support dates.
- A new stable major is to be included following an explicit target decision.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: After acceptance of D-013, closed calendar coordination and developed the independent framework/EF baseline as the next real product decision with recommendation A; a user decision is pending.
- 2026-10-29: Checked official Microsoft primary sources; preserved the concrete EF/runtime support-date discrepancy visibly, claimed no Graph runtime evidence.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: The user specifies .NET 10 exclusively and clarifies that the required Doka provider exists only starting with .NET 10. The older line previously offered was therefore no suitable alternative; no backport or provider switch commissioned.

- 2026-10-29: Added the record to the standalone repository corpus; preserved sources and contract/case identifiers. Inclusion grants no new acceptance or implementation confirmation.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

[D-017](D-017-project-and-testing-baseline.md) documents the concrete build/test
baseline. FB acceptance is recorded in the decision history below. Package
metadata or a core build does not confirm executed provider qualification.

### Sources

- [.NET and .NET Core support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) (primary source; retrieved 2026-10-29).
- [EF Core releases and planning](https://learn.microsoft.com/en-us/ef/core/what-is-new/) (primary source; retrieved 2026-10-29).
- [EF Core 10 runtime and SDK requirements](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/whatsnew) (primary source; retrieved 2026-10-29).
