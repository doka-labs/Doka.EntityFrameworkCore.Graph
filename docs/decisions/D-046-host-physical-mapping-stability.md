---
id: D-046
status: implemented
date: 2026-12-11
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Host physical-mapping stability and available native MariaDB table qualification"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-046 -- Preserve Host physical mappings without an additional SHOW privilege

## Context and Problem Statement

Graph uses the Host's EF mappings, native session and transaction. A temporary table can shadow a
permanent table with the same database and name, including an identical column declaration. A view can
also expose compatible scalar metadata. Column types alone do not establish the intended object kind
or transactional engine.

The inspected MariaDB 11.4.13, 11.8.9 and 12.3.3 catalogs include session temporary tables and permanent
objects. A TEMPORARY status column and a complete session-temporary inventory are
different capabilities: MariaDB 10.11 has the column but does not enumerate local
temporary tables; documented enumeration begins at 11.2. MySQL TABLES excludes
temporary tables. No column-name test alone proves the absence of a shadow. The 10.11.19 catalog exposes permanent-table, view and engine facts but does not enumerate
session temporary tables in the same way. A successful legacy catalog lookup cannot universally
exclude an existing identical temporary shadow. SHOW CREATE has a separate table-level privilege
check; a column-level SELECT grant does not imply that access.

## Decision Drivers

- Preserve ordinary table-only and column-only SELECT operation without an additional SHOW privilege.
- Keep physical mappings, transaction ownership and session stability with the Host.
- Use available native checks without claiming detection of every Host precondition violation.
- Preserve complete modern temporary-object checks and actual execution/input/result provenance.
- Share one catalog reader and operation-local facts rather than maintain a second object-proof path.

## Considered Options

- Host physical-mapping stability with available native checks
- Require an additional object-proof privilege profile on legacy MariaDB

## Decision Outcome

Chosen option: "Host physical-mapping stability with available native checks", because the Host owns
the mapping and session, while ordinary SELECT access must not silently acquire a new administrative
prerequisite.

The Host must preserve the configured permanent physical objects and their declared mapping for the
whole operation. This includes preventing same-name temporary shadows and uncoordinated schema,
routing or transaction changes through callbacks or other same-session work. These duties also apply
on newer servers; a catalog observation is not isolation from arbitrary privileged Host code.

Graph performs the available native catalog, mapping, engine, index, lease and transaction checks.
The MariaDB 10.11 route uses its available permanent-object catalog under this Host precondition.
It rejects visible views, incompatible kinds, missing or ambiguous catalog results and unsuitable
engines where required. It does not claim that the legacy catalog proves absence of every temporary
shadow. There is no public trust switch, automatic privilege grant or additional SHOW requirement.

The existing modern route retains every same-address catalog row before checking kind and temporary
status. A temporary or other nonbase row, including a shadow beside its permanent namesake, cannot
be filtered away to manufacture positive qualification.

Route eligibility comes from the genuine native VERSION() facts already owned by the current session
or scope, independently of Host-configured provider version options. The parsed eligibility is reused
by the existing scope-local table cache. Failed table observations are not cached, and compensation,
scope completion or loss of the native epoch revokes retained table facts. The approved legacy family
is MariaDB 10.11; the existing modern eligibility policy remains unchanged. Pinned native matrix runs,
not this decision alone, establish the actually qualified server patches.

### Consequences

- Good, because least-privilege SELECT users retain the existing application access contract.
- Good, because native provenance, modern shadow detection and one shared catalog implementation remain intact.
- Bad, because a Host that violates the legacy no-shadow precondition can make physical resolution
  differ from the permanent catalog without universal detection by Graph.
- Bad, because deployment owners must enforce mapping and session stability even when callbacks or
  privileged same-session code can otherwise change the namespace.

### Confirmation

On 2026-10-31, the frozen implementation built all seven Release projects with zero warnings and
errors. The three linked native test classes passed 123/123 cases, with zero failures or skipped
cases, on the four pinned MariaDB targets. The repeated table/catalog matrix contributed the same
119 cases; the official native rollback cache-hit regression added one case per target:

| Native target | Table/catalog cases | Native rollback cache-hit cases | Total passed | Failed or skipped |
| --- | ---: | ---: | ---: | ---: |
| 10.11.19 | 29 | 1 | 30 | 0 |
| 11.4.13 | 30 | 1 | 31 | 0 |
| 11.8.9 | 30 | 1 | 31 | 0 |
| 12.3.3 | 30 | 1 | 31 | 0 |

The pinned image versions come from the repository's image manifest. The native profile selection
uses the actual VERSION() response rather than the configured provider version. These runs confirmed:

- Table-only and column-only SELECT accounts complete actual Graph table qualification without a
  Graph-issued SHOW CREATE command. The column-only control receives the actual native SHOW denial;
  the table-level SELECT control succeeds under the server's existing SHOW access rule.
- Finite values preserve Unicode, controls, ordinals, charset/collation, Host work and savepoints.
  Original native result authority, parameter identity, supplied-token cancellation and independent
  cleanup ownership remain effective on all four targets.
- Visible views are rejected on every target. Modern same-name temporary shadows are rejected on
  11.4.13, 11.8.9 and 12.3.3 without discarding conflicting catalog rows.
- The controlled legacy witness confirms the limit: same-session reads resolve the temporary row,
  an independent session sees the permanent row, and the 10.11.19 catalog reports only the permanent
  object. The modern catalog exposes both objects. This deliberately violates the Host precondition
  to observe available evidence; it asserts neither Graph admission nor universal legacy detection.
- Suppressed or redirected catalog answers cannot replace genuine native authority, including on
  10.11.19 where temporary inventory is incomplete.
- Table facts are reused inside the original scope and rejected after compensation and scope close.
- After genuine native protection and cached table qualification, an official rollback of the captured
  native transaction makes a direct request through that same retained cache fail with SessionChanged,
  without another table-catalog dispatch. The EF wrapper still references the ended transaction.
  A raw same-session activity sample is zero, and an independent connection observes the committed
  row while the uncommitted Host-prefix row is absent. The shared outer runner preserves the exact
  original cache exception and ordered cleanup objects, with Unknown disposition. Fixture-issued
  rollback does not establish qualified engine-origin Host abort or a usable original Host epoch.

Reproduce this bounded matrix from the repository root with Docker available:

```sh
DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests \
  --configuration Release -- \
  --filter-class "*GraphFiniteColumnObservationTests" --filter-class "*GraphNativeMetadataOriginTests" \
  --filter-class "*GraphNativeTableEpochTests"
```

Expected result: 123 passed, zero failed or skipped. This confirms the selected table/catalog/Host
contract and the official native rollback cache-hit schedule on these source inputs and pinned
patches. It does not qualify every possible session or transaction transition, establish completion
of the Graph implementation, qualify other server patches or replace remaining integration checks.

## Pros and Cons of the Options

### Host physical-mapping stability with available native checks

- Good, because appropriate existing SELECT grants suffice for the available native catalog route.
- Good, because mapping ownership and one shared implementation stay explicit.
- Bad, because 10.11 cannot universally detect an identical preexisting temporary shadow.

### Require an additional object-proof privilege profile on legacy MariaDB

- Good, because an appropriately privileged resolved-object observation can distinguish more legacy
  object forms than the ordinary catalog alone.
- Bad, because column-only SELECT users would need a different permission profile or lose dependent
  operations; Graph cannot grant that access or assume it already exists.
- Bad, because SHOW-based inspection still cannot isolate the library from arbitrary later privileged
  session changes and would introduce another qualification path to maintain.

## More Information

This decision adds an explicit deployment and Host responsibility. It does not weaken original native
reader/input authority from [D-045](D-045-authoritative-native-read-inputs-and-results.md), protection
ordering from [D-044](D-044-native-protection-before-savepoint.md), or shared native lifecycle ownership
from [D-038](D-038-shared-native-session-lifetime.md). It does not authorize changing the Host's schema,
grants, isolation, routing, transaction or temporary-table population automatically.

### Re-evaluation Triggers

- Another supported native profile supplies a low-privilege resolved-object primitive with different
  guarantees, or a catalog change invalidates an existing profile assumption.
- Applications need operation below the documented Host physical-mapping precondition.
- A native counterexample shows that the available catalog, privilege, alias, engine or retained-lock
  contract differs from the pinned qualification matrix.

### Decision History

- 2026-10-31: Decision recorded with status proposed.
- 2026-10-31: Status changed from proposed to accepted.
- 2026-10-31: Dominic Kalkbrenner selected the Host stability contract without an additional SHOW
  requirement. Native confirmation was still pending when that implementation was recorded.
- 2026-10-31: Confirmed the bounded table/catalog/Host contract with 119 passing native cases across
  the four pinned MariaDB patches and zero failures/skips; broader integration remains separate.
- 2026-10-31: Repeated all 119 cases and confirmed four additional official native rollback cache-hit
  cases, for 123 passing cases with zero failures/skips. The original failure and conservative cleanup
  disposition remain intact; other native epoch transitions and broader integration remain separate.
- 2026-11-03: Clarified temporary-status-column presence versus session-temporary enumeration while centralizing native feature baselines. The accepted Host physical-mapping obligation and no-additional-SHOW-rights decision are unchanged.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.

- 2026-11-19: Updated current image-catalog source references without changing approval or native
  behavior.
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
- 2026-11-29: Pointed the Host contract link to the provider setup guide, which
  holds it; the decision is unchanged.
- 2026-12-11: The image catalog reference points to `docker/compose.yml`, which
  replaced `docker/database-images.Dockerfile` under D-077.

### Implementation References

- [Native table facts and shared cache](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mapping/MySqlGraphNativeTableFacts.cs).
- [Native runtime facts](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphRuntimeFacts.cs).
- [Finite observation, privileges and catalog inventory tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Proofs/GraphFiniteColumnObservationTests.cs).
- [Native metadata origin tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Proofs/GraphNativeMetadataOriginTests.cs).
- [Native rollback cache-hit tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Proofs/GraphNativeTableEpochTests.cs).
- [Pinned native image manifest](../../docker/compose.yml).
- [Public Host contract](../guides/provider-setup.md#host-physical-mappings).

The linked source and tests implement the bounded contract confirmed above. Native epoch coverage
includes the tested official rollback schedule; it does not establish every other lifecycle transition.
Broader Graph integration remains separate. No whole-phase completion follows from these results.

### Sources

- [MariaDB TABLES column versus local temporary inventory](https://mariadb.com/docs/server/reference/system-tables/information-schema/information-schema-tables/information-schema-tables-table) (primary source; retrieved 2026-11-03).
- [MySQL TABLES excludes temporary tables](https://dev.mysql.com/doc/refman/8.4/en/information-schema-tables-table.html) (primary source; retrieved 2026-11-03).

- [MariaDB 10.11.19 catalog, object-kind and SHOW implementation](https://github.com/MariaDB/server/blob/mariadb-10.11.19/sql/sql_show.cc) (primary source; retrieved 2026-10-31)
- [MariaDB 10.11.19 column-grant access checks](https://github.com/MariaDB/server/blob/mariadb-10.11.19/sql/sql_acl.cc) (primary source; retrieved 2026-10-31)
- [MariaDB 11.4.13 permanent and session-temporary catalog enumeration](https://github.com/MariaDB/server/blob/mariadb-11.4.13/sql/sql_show.cc) (primary source; retrieved 2026-10-31)
- [MariaDB 11.8.9 permanent and session-temporary catalog enumeration](https://github.com/MariaDB/server/blob/mariadb-11.8.9/sql/sql_show.cc) (primary source; retrieved 2026-10-31)
- [MariaDB 12.3.3 permanent and session-temporary catalog enumeration](https://github.com/MariaDB/server/blob/mariadb-12.3.3/sql/sql_show.cc) (primary source; retrieved 2026-10-31)
- [MariaDB VERSION function and configurable version strings](https://mariadb.com/docs/server/reference/sql-functions/secondary-functions/information-functions/version) (primary source; retrieved 2026-10-31)
