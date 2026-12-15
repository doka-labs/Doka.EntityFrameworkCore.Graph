---
id: D-015
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Secondary SQL Server support with bounded provider-specific investment and no constraint on primary providers"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-015 -- Bound SQL Server investment while preserving primary provider work

## Context and Problem Statement

SQL Server serves as a secondary additional provider to broaden the
provider range. MariaDB is the primary reference; MySQL and MariaDB
must use the shared Doka adapter. The .NET 10/EF Core 10 baseline from
[D-014](D-014-framework-and-ef-core-baseline.md) is preserved.

The user confirms the existing direction and clarifies: SQL Server
remains second-class; given the user's experience in another project,
it should not consume too much time. The priority therefore also
specifies a limit for custom provider-specific solutions, rather than
merely ordering otherwise unlimited parity work.

Known consumer needs are no automatic full Graph support commitment.
In particular, a recorded SQL Server version/compatibility matrix creates
no obligation to cover every Graph feature through a custom SQL Server
path built specifically for it. Supported operations must nevertheless
correctly fulfill their domain and transactional contracts.

## Decision Drivers

- Preserve the explicit user priority and bounded SQL Server effort.
- Neither restrict MariaDB, MySQL, PostgreSQL, and SQLite nor delay them through SQL Server-specific work.
- Reuse shared semantics and existing execution components.
- Distinguish small isolated adapter adjustments from independent special-purpose subsystems.
- Keep actual support limits visible rather than claiming unverified parity.
- Invent no fixed hours, lines-of-code, or percentage quota without user determination.

## Considered Options

- A: Reuse shared execution and keep SQL Server adaptations bounded
- B: Require complete SQL Server parity regardless of provider-specific investment

## Decision Outcome

Chosen option: "A: Reuse shared execution and keep SQL Server adaptations bounded", because
SQL Server is explicitly a secondary additional provider with a bounded
investment scope. Shared paths and locally bounded adjustments fit this
role; an automatic obligation to keep adding custom solutions would
contradict the user's priority.

The user explicitly specified bounded SQL Server effort and confirmed
the remaining direction. A makes this requirement concrete as follows:

- Shared graph algorithms and already existing qualifiable execution
  components are the first path. Small isolated SQL/EF adapter adjustments
  remain part of the intended provider work.
- Larger SQL Server-specific search procedures, custom planners,
  additional state/maintenance systems, or extensive compatibility
  special paths are not silently commissioned as necessary parity work.
  A concrete need of this kind receives a separate, bounded assessment.
- Technical impossibility need not first be proved before disproportionate
  SQL Server-specific work can be assessed. Technical feasibility alone
  does not override its bounded priority.
- SQL Server neither blocks nor distorts work for the other providers.
  A SQL Server combination not yet qualified is not presented as already
  delivered.
- No arbitrary feature area is categorically removed today, nor is SQL
  Server removed. Concrete support derives from the viable qualified
  scope; necessary changes to already promised contracts are made
  explicitly visible.

### Consequences

- Good, because SQL Server special cases do not determine the primary architecture or its further development.
- Good, because existing shared paths remain usable without preemptive duplicate graph logic.
- Good, because a bounded additional-provider role cannot grow into an unlimited parity obligation.
- Bad, because SQL Server may receive fewer qualified features or combinations than other providers.
- Bad, because these limits require documentation and the same qualified capability information used during execution.

### Confirmation

This record documents an already explicitly established project priority. The
following evidence applies to the Graph implementation. Each row identifies a
separate case with one Arrange/Act/Assert sequence.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| SP-001 | An operation can be represented with a shared graph component and local SQL Server adjustment. | Design the execution path and qualify it later. | Shared semantics reused, no second independent graph engine. |
| SP-002 | A SQL Server combination would require an independent planner or custom state/maintenance system. | Classify the concrete special need. | No implicit implementation commission; bounded separate assessment without delaying primary provider work. |
| SP-003 | A SQL Server special case would be technically solvable but require extensive isolated special logic. | Assess effort and benefit based on the concrete finding. | Technical feasibility alone forces no complete parity; no change to other provider contracts. |
| SP-004 | A SQL Server operation is promised as supported. | Check result, context, atomicity, consistency, and budget contracts. | Full correctness for the promised combination; second-class status permits neither incorrect results nor ignored guarantees. |
| SP-005 | Recorded consumer needs cover multiple SQL Server engine/level combinations that Graph has not yet qualified. | Check the support matrix and capability information. | Needs remain visible but are not presented as an automatically approved Graph parity matrix or one that must be delivered in full. |

## Pros and Cons of the Options

### A: Reuse shared execution and keep SQL Server adaptations bounded

- Good, because the additional provider uses existing domain and technical components wherever possible.
- Good, because new special-purpose subsystems receive concrete assessment instead of automatic commissioning.
- Bad, because achievable SQL Server support depends on viable shared paths.
- Bad, because visible limits must be documented for applications.

### B: Require complete SQL Server parity regardless of provider-specific investment

- Good, because applications could expect the same complete feature set regardless of the special path required.
- Good, because an explicit full-parity commitment would unambiguously define support scope.
- Bad, because each further SQL Server peculiarity could force additional custom solutions.
- Bad, because this contradicts the explicit bounded investment priority and can affect primary work.

## More Information

#### 1. Boundary without an invented effort threshold

Small and isolated is assessed in the concrete design, rather than
through a subsequently invented hours or lines-of-code quota. Clear
adapter responsibility, reuse of shared rules, bounded dependencies,
and locally understandable changes are decisive.

An existing shared DB workset coordinator does not become unwanted
special effort solely because SQL Server needs its SQL adapter. In
contrast, a search, state, or maintenance system newly designed
exclusively for SQL Server is a special need requiring explicit
assessment. This implies no blanket prohibition on weighted or temporal
features that shared components can already serve correctly.

#### 2. Support, correctness, and independent consumer needs

Prioritization relaxes neither result correctness nor promised transaction,
context, error, and budget contracts. Missing support is identified
visibly; it is not disguised as success through unsafe client fallback
or truncation.

The priority limits Graph's own commitment. It does not change a
consumer's independent, more extensive SQL Server requirement in that
consumer's specification. The difference must still be addressed visibly
before such integration; a Graph matrix does not automatically fulfill
the entire consumer need.

No already recorded requirement line is deleted from the provenance
list. Recording it is nevertheless neither an independent full Graph
delivery commitment nor a prerequisite for progress on other providers.
The boundary is explicitly named for SQL Server; it reduces no promised
primary provider features.

#### 3. Delivery and evidence limits

Effort classification is no completed runtime qualification. The
mandatory pre-plan and delivery sequence also apply to this adapter.
Neither a separate provider scheduler nor custom effort-tracking
infrastructure is introduced.

Implementation follows the accepted overall commission. CI, workflows,
and release remain deferred. Diagnostic measurements and rejection of
hardware/load-dependent performance gates remain binding.

### Re-evaluation Triggers

- A concrete user need requires a SQL Server feature not previously promised.
- An adapter change grows into an independent SQL Server-specific subsystem.
- A proposed SQL Server adjustment would impair shared contracts or primary providers.
- The user explicitly changes the existing priority or a concrete support scope.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: Documented the explicit user clarification: SQL Server remains second-class with bounded time/special effort; the remaining direction is confirmed. Inferred neither blanket feature removal nor a full-parity commitment from it.

- 2026-10-29: Added the record to the standalone repository corpus; preserved sources and contract/case identifiers. Inclusion grants no new acceptance or implementation confirmation.
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-12-15: Linked the adapter and its native test workflow. The release
  candidate run 48871110901 of 10.0.0-rc.2 passed the provider suite on
  SQL Server 2019, 2022 and 2025; the investment boundary is unchanged.

### Implementation References

- [Query execution](../../src/Doka.EntityFrameworkCore.Graph.SqlServer/Queries/SqlServerGraphQueryExecutor.cs),
  [mutations](../../src/Doka.EntityFrameworkCore.Graph.SqlServer/Mutations/SqlServerGraphMutationDialect.cs) and
  [read admission](../../src/Doka.EntityFrameworkCore.Graph.SqlServer/Storage/SqlServerGraphReadPlatform.cs)
  adapt the shared relational execution to SQL Server.
- [SQL Server tests](../../.github/workflows/tests-sqlserver.yml) run the provider
  suite natively on SQL Server 2019, 2022 and 2025 in the CI and in every
  release candidate.

### Sources

- No external sources; repository evidence only.
