---
id: D-029
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Existing MySqlConnector security floor and reproducible Graph dependency resolution"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-029 -- Pin the patched native driver and retain locked dependency graphs

## Context and Problem Statement

Restoring the new MySQL/MariaDB Graph integration resolved the existing
Doka provider's transitive MySqlConnector dependency to 2.5.0 and emitted
NU1902 for GHSA-473q-m89c-ghf8. The advisory concerns password disclosure
to a man-in-the-middle in a specific zero-configuration TLS configuration;
the installed package warning is evidence of a vulnerable dependency, not
evidence that this repository has suffered an exploit.

The initial 2026-10-29 Doka.EntityFrameworkCore.MySql 10.6.2 package declares MySqlConnector
`[2.5.0, 3.0.0)`. The driver's documented patched minimum is 2.6.1; 2.6.2
was the current published stable release when checked on 2026-10-29 and
fits that existing major-version range. The decision is how to select and
reproduce a patched dependency graph while preserving the EF-free core.

## Decision Drivers

- Resolve the actual vulnerable transitive package without audit suppression.
- Stay within the existing provider's declared driver range.
- Keep the core and common EF facade independent of the native driver.
- Reproduce the complete resolved graph in local and later CI qualification.
- Preserve host TLS, authentication, connection and transaction ownership.
- Retain actual native compatibility testing after the same-major update.

## Considered Options

- Direct native driver minimum with package lock files and nonshipping-consumer transitive pinning
- Retain transitive 2.5.0 and require a host TLS workaround
- Replace the native provider or introduce a different driver

## Decision Outcome

Chosen option: "Direct native driver minimum with package lock files and nonshipping-consumer transitive pinning", because
it removes the reported vulnerable version through the existing supported
dependency range and makes the resolved graph reviewable and reproducible.

The selected dependency baseline now uses Doka.EntityFrameworkCore.MySql
10.7.0 and MySqlConnector 3.0.0. The shipping MySql adapter directly references
the driver APIs it consumes and declares `[3.0.0,4.0.0)` compatibility; its
Doka provider range is `[10.7.0,10.8.0)`. The new floor consumes the published
binary-GUID escaping correction, so native controls must require success for
prepared and unprepared commands. Core and common EF do not acquire a native
driver dependency. Actual execution and package evidence remain separately
required; changing the selection does not qualify changed binaries.

Central transitive pinning belongs only to the nonshipping consumer project trees:
`tests`, `samples`, `benchmarks` and `eng`. Their layered build policies replace
the former per-project list. Shipping libraries use explicit dependency bounds
and retained lock files instead of transitive promotion into package metadata.
Locked production restore must reject unexpected resolution drift; the current
pack/restore repair and its execution proof were tracked in a review
register outside the repository.

The original selection updated the existing dependency within its declared
major range. The November 21, 2026 request explicitly authorizes the subsequent
3.0.0 major update together with Doka 10.7.0, whose declared driver range
admits it. It introduces no replacement provider or driver family.
It does not disable NuGet auditing, downgrade warnings or change a host's
TLS/authentication settings. Approval or research for another provider is
a separate decision and does not establish support through this record.

### Consequences

- Good, because ordinary restore selects a version beyond the advisory's
  patched minimum without replacing the selected Doka provider family.
- Good, because lock files expose exact package versions and content hashes
  and preserve the core/native dependency boundary.
- Bad, because a lock file is a snapshot; later security advisories still
  require an audit and deliberate refresh.
- Bad, because 2.6 includes behavior changes relevant to binary Guid reads,
  parameter parsing and transactions; version-range compatibility alone
  cannot prove the Graph native operations.

### Confirmation

The following paragraphs preserve the initial 2026-10-29 five-project
dependency snapshot. They do not describe the current project count, provider
selection or transitive-pinning scope.

The observed trigger has occurred: restore emitted NU1902 for the actual
2.5.0 resolution. After the scoped 2.6.2 pin, standard restore succeeded
for all five projects. The generated lock files were inspected as ASCII:
core has zero packages, common EF has 14, native MySQL/MariaDB has 18,
core tests have 17 and EF tests have 55. Only the native adapter and EF
tests resolve MySqlConnector, both at 2.6.2. These observations confirm
the selected graph and dependency isolation; they do not certify native
runtime compatibility.

On 2026-10-29, `dotnet restore Doka.Graph.slnx --locked-mode` succeeded
for all five projects with the recorded resolutions. The explicit audit
`dotnet package list --project Doka.Graph.slnx --include-transitive --vulnerable --no-restore`
reported no known vulnerable packages for any of those projects from the
consulted NuGet source. This is an advisory snapshot, not a guarantee about
future disclosures or native runtime behavior.

A disposable copy of the core and core-test projects provided the negative
control: changing the required Microsoft.NET.Test.Sdk version from 18.11.0
to 18.10.0 while retaining its lock caused locked restore to fail with
NU1004. All seven original project, configuration and lock inputs retained
their exact hashes. The copy was removed; product locks were not changed.

The subsequent full Release build passed with zero warnings/errors and
the EF/offline-model suite passed all 129 cases. Native provider
qualification must still execute supported MySQL/MariaDB operations with
the resolved 2.6.2 binary, including binary Guid representation, parameters,
active transactions, cancellation and failure/rollback behavior.

At that checkpoint native compatibility remained pending; successful restore or
product compilation was not that proof. Later qualification is recorded in the
decision history below, not in this initial restore result.

## Pros and Cons of the Options

### Direct native driver minimum with package lock files and nonshipping-consumer transitive pinning

- Good, because the patched version fits the published `2.5.0, 3.0.0)`
  dependency contract and does not require a provider fork.
- Good, because direct native ownership and executable-only pinning leave the EF-free core and common facade
  without a MySqlConnector package dependency.
- Bad, because lock updates and audits need explicit review as dependency
  metadata and advisory state change.

### Retain transitive 2.5.0 and require a host TLS workaround

- Good, because the advisory documents configurations that avoid its
  specific vulnerable authentication path.
- Bad, because the vulnerable package and restore warning remain in the
  shipped dependency graph.
- Bad, because imposing host connection changes would cross the existing
  ownership boundary and would not repair the library dependency floor.

### Replace the native provider or introduce a different driver

- Good, because a deliberate provider migration could address requirements
  beyond this advisory when independently justified and qualified.
- Bad, because it changes the EF/native integration contract and adds a
  separate dependency and compatibility decision unrelated to this trigger.
- Bad, because a different provider is not evidence that the existing
  MySQL/MariaDB Graph contract remains intact.

## More Information

The advisory describes `VerifyCA`/`VerifyFull` without an explicit CA
certificate, where a clear-text authentication response can precede the
certificate-fingerprint rejection. The library update addresses the
reported driver defect. A particular host's TLS posture, authentication
configuration or exposure remains a separate fact; no connection-string
change follows automatically from this record.

The initially inspected 2026-10-29 Doka 10.6.2 package identifies source commit
`6e2618140d821bd6befdf46181fcb82dca323c4f`. Its NuSpec declares EF relational
`[10.0.8, 10.1.0)` and the MySqlConnector range above. At that checkpoint, the Graph integration
used EF 10.0.14 and driver 2.6.2 within those declared ranges. These are
dependency compatibility facts, not a substitute for executing native
provider behavior.

The 2.6 release line changed binary-column Guid detection, SQL parameter
parsing and transaction cleanup. Native qualification must use its actual
resolved binary and inspect the resulting typed values, command parameters
and transaction state. A passing test against a different driver version,
or offline DDL without opening a connection, cannot close that obligation.

Lock files are intentional source-controlled dependency artifacts, distinct
from compiled binaries and restore/build caches. Lock generation does not
freeze security policy: new advisories, changed provider ranges or deliberate
package updates trigger a new audited resolution. No new CI, release or
dependency-management framework is introduced by this proposal.

These locks reproduce this repository's solution builds. A consuming
application resolves its own dependency graph and does not inherit a
library's lock file. Its actual resolved driver and audit results remain
part of that application's qualification.

### Re-evaluation Triggers

- A new advisory affects any locked direct or transitive dependency.
- Doka changes its supported driver or EF dependency range.
- Locked restore disagrees with the reviewed package graph or content hashes.
- Actual resolved-driver execution changes Guid, parameter or transaction behavior
  required by the Graph contract.
- Another provider or a new driver major becomes a separately approved need.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recorded the observed NU1902 trigger, scoped same-major 2.6.2
  selection and successful standard restore; locked restore, explicit audit
  and native execution confirmation remained pending.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the [decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.
- 2026-11-04: Updated the current outcome to the approved Doka 10.6.3 baseline, direct shipping driver floor and nonshipping consumer-tree transitive-pinning policy. The original five-project restore observations remain historical. This documentation correction does not accept the proposal or establish current pack/restore execution.
- 2026-11-05: The user explicitly approved Doka 10.6.4 integration and the repaired fixed-binary reader. The shipping provider floor is 10.6.4; MySqlConnector qualification remains 2.6.2 and its shipping range is unchanged. This dependency approval does not accept the rest of this proposed record. See the separate focused qualification in coverage.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-21: The user explicitly authorized Doka 10.7.0, MySqlConnector 3.0.0,
  SafeMigrations 10.7.3 and compatible dependency servicing within .NET 10.
  Updated the current provider/driver floors and GUID success contract; retained
  all earlier restore and failure observations as historical evidence. This
  implementation authorization does not accept the proposed record or establish
  new restore, package or native execution results.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: The engineering tools project moved to the tests, which share
  their transitive pinning; the decision is unchanged.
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
- 2026-11-29: Wrote the exclusive upper bounds of the compatibility ranges without
  a prerelease suffix, as the shared release tooling requires; the decision is
  unchanged.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Central dependency versions and shipping bounds](../../Directory.Packages.props)
  and [shared lock-file settings](../../Directory.Build.props).
- Nonshipping transitive pinning: [tests](../../tests/Directory.Build.props),
  [samples](../../samples/Directory.Build.props) and [benchmarks](../../benchmarks/Directory.Build.props).
- [Shipping package policy](../../src/Directory.Build.props); current locked
  restore and pack execution remain separate confirmation requirements.
- [Native integration project](../../src/Doka.EntityFrameworkCore.Graph.MySql/Doka.EntityFrameworkCore.Graph.MySql.csproj)
  and [EF acceptance project](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Doka.EntityFrameworkCore.Graph.Tests.csproj).
- Examples of retained lock files: [Core lock](../../src/Doka.Graph/packages.lock.json),
  [common EF lock](../../src/Doka.EntityFrameworkCore.Graph/packages.lock.json),
  [native integration lock](../../src/Doka.EntityFrameworkCore.Graph.MySql/packages.lock.json),
  [core-test lock](../../tests/Doka.Graph.Tests/packages.lock.json)
  and [EF-test lock](../../tests/Doka.EntityFrameworkCore.Graph.Tests/packages.lock.json).
- [EF-free core project](../../src/Doka.Graph/Doka.Graph.csproj) retains no
  database driver dependency. The initial locked restore/advisory audit and
  later native qualification retain their own dated inputs and boundaries.

### Sources

- [MySqlConnector 3.0.0 version history](https://mysqlconnector.net/overview/version-history/#300) (primary source; retrieved 2026-11-21)
- [Doka.EntityFrameworkCore.MySql 10.7.0 package](https://www.nuget.org/packages/Doka.EntityFrameworkCore.MySql/10.7.0) (primary source; retrieved 2026-11-21)

- [MySqlConnector advisory GHSA-473q-m89c-ghf8](https://github.com/mysql-net/MySqlConnector/security/advisories/GHSA-473q-m89c-ghf8) (primary source; retrieved 2026-10-29)
- [MySqlConnector 2.6.1 patched release](https://github.com/mysql-net/MySqlConnector/releases/tag/2.6.1) (primary source; retrieved 2026-10-29)
- [MySqlConnector 2.6.2 release](https://github.com/mysql-net/MySqlConnector/releases/tag/2.6.2) (primary source; retrieved 2026-10-29)
- [MySqlConnector 2.6.0 behavior changes](https://github.com/mysql-net/MySqlConnector/releases/tag/2.6.0) (primary source; retrieved 2026-10-29)
- [MySqlConnector 2.6.2 package](https://www.nuget.org/packages/MySqlConnector/2.6.2) (primary source; retrieved 2026-10-29)
- [Doka.EntityFrameworkCore.MySql 10.6.2 package](https://www.nuget.org/packages/Doka.EntityFrameworkCore.MySql/10.6.2) (primary source; retrieved 2026-10-29)
- [Microsoft package-list command](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-package-list) (primary source; retrieved 2026-10-29)
- [NuGet dependency locking](https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files#locking-dependencies) (primary source; retrieved 2026-10-29)
