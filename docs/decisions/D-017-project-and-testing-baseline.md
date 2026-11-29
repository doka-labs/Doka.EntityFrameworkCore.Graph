---
id: D-017
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Concrete initial .NET 10 build and explicitly approved xUnit v3 test baseline"
supersedes: []
superseded-by: []
amends: []
amended-by: [D-067]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-017 -- Centralize the .NET 10 build and approved xUnit v3 baseline

## Context and Problem Statement

[D-014](D-014-framework-and-ef-core-baseline.md) fixes .NET 10 and EF Core
10 as the sole initial major line. The repository needs reproducible
concrete build/test inputs without silently adding third-party tools or
coupling the EF-free semantic core to a provider.

The initial version snapshot checked official vendor and package-registry
metadata on 2026-10-29. It identifies SDK 10.0.403, Microsoft EF packages
10.0.14, Doka 10.6.2 and Npgsql EF provider 10.0.3. These observations do
not prove runtime compatibility of a graph operation or qualify a native
database version.

The user explicitly approved xUnit v3 using `xunit.v3.mtp-off` 4.0.2,
`xunit.runner.visualstudio` 4.0.1 and `Microsoft.NET.Test.Sdk` 18.11.0.
The test packages remain test-only. That approval does not cover an
additional property-testing, container, benchmark or analyzer framework.

## Decision Drivers

- Preserve the accepted sole .NET/EF 10 baseline and an EF-free core.
- Keep package versions coherent and visible in one configuration owner.
- Use the explicitly approved test family without an independent test
  runner/framework implementation.
- Make exact semantic tests and native provider qualification distinct.
- Avoid hardware/load-dependent test thresholds and unrelated automation.
- Keep package boundaries aligned with semantic and provider ownership.

## Considered Options

- Central build and package configuration with one approved test family
- Independent build and test conventions in each project

## Decision Outcome

Chosen option: "Central build and package configuration with one approved test family", because
the repository can maintain one actual version and compiler policy while
keeping test dependencies out of consumable libraries.

The initial build selects SDK 10.0.403 and `net10.0`. Central package
versions cover actual consumers; a listed future provider target is not
an already implemented adapter. EF integration and providers use the
qualified 10.x line, with all Microsoft EF references on the same patch.
The approved xUnit family supplies tests; no new testing framework is
introduced by implication.

The build follows the sibling repositories' SDK diagnostics and approved
PublicApiAnalyzers. The temporary SDK-path constructor task and its separate
child-build harness are removed. Explicit regular constructors remain the
source/editor/review policy across libraries, tests, examples and benchmarks;
positional records remain allowed. No additional compiler API package or
custom constructor analyzer is introduced by a conditional approval limited
to packages already used in the sibling repositories. This does not claim
that the SDK rejects every future primary constructor as a build error.

### Consequences

- Good, because compiler, nullable and documentation policy have one
  owner and do not drift between sibling projects.
- Good, because consumers of the EF-free core do not receive EF or test
  dependencies.
- Good, because the approved xUnit suite can run through ordinary
  `dotnet test` tooling without a custom test harness.
- Bad, because a version update requires checking the affected package
  dependency ranges and actual provider execution again.
- Bad, because consistent metadata and successful compilation still do
  not establish native query, transaction or cleanup correctness.

### Confirmation

Required checks are:

1. Inspect the resolved SDK and compile every project in Release with
   nullable analysis and public XML documentation enabled.
2. Run the xUnit v3 suite through `dotnet test`; verify test discovery and
   actual assertions rather than treating a successful build as a run.
3. Inspect the core dependency graph: no EF, provider or test-framework
   dependency may appear in `Doka.Graph`.
4. Inspect the test dependency graph: approved test packages stay private
   to test projects and do not become package consumers' dependencies.
5. Execute the relevant provider matrix with actual server/driver/EF
   versions. Package ranges alone do not satisfy FB-002 or FB-004.
6. Confirm no CI/workflow/release files, Python verification framework or
   machine-dependent pass/fail performance thresholds were added.

These checks are required acceptance work. Their executed results are the TRX
results of the CI and release runs, rather than inferred from this record's
status.

## Pros and Cons of the Options

### Central build and package configuration with one approved test family

- Good, because changing one compiler or package rule has controlled
  impact across its actual consumers.
- Good, because one approved test family keeps assertion/discovery
  conventions consistent and permits ordinary local test commands.
- Bad, because a central update can affect several projects and needs
  targeted dependency and runtime checks.

### Independent build and test conventions in each project

- Good, because a project can make an isolated tooling change without
  immediately changing unrelated projects.
- Good, because exceptional native test-host needs can be configured
  locally where they actually arise.
- Bad, because repeated version/compiler settings can diverge and make
  the same source contract compile or execute differently across suites.
- Bad, because multiple unapproved framework families increase
  maintenance and dependency ownership without a demonstrated need.

## More Information

#### Initial version inputs

| Component | Version | Role and limit |
| --- | --- | --- |
| .NET SDK | 10.0.403 | Concrete initial compiler/build selection, checked 2026-10-29. |
| Microsoft.EntityFrameworkCore and Microsoft EF provider packages | 10.0.14 | Initial common EF patch; all Microsoft EF references stay aligned. |
| Doka.EntityFrameworkCore.MySql | 10.6.2 | Mandated provider for the shared MariaDB/MySQL adapter. |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.3 | Initial PostgreSQL EF provider input, subject to native qualification. |
| xunit.v3.mtp-off | 4.0.2 | Explicitly approved xUnit v3 test family; test-only. |
| xunit.runner.visualstudio | 4.0.1 | Explicitly approved test discovery/execution adapter; test-only. |
| Microsoft.NET.Test.Sdk | 18.11.0 | Explicitly approved test tooling; test-only. |

These are dated inputs. This record does not claim they remain the latest
release indefinitely. Future use rechecks the primary sources and
dependency ranges, and records material changes in this history.

#### Package responsibility

The mandated shared provider boundary is
`Doka.EntityFrameworkCore.Graph.MySql`, using Doka for MariaDB and MySQL.
They are not split into two maintained graph adapters. The implementation
organizes the EF-free semantics in `Doka.Graph`, common EF integration in
`Doka.EntityFrameworkCore.Graph`, and native adaptations in Postgres,
Sqlite and SqlServer packages. The latter file/package organization is a
technical realization of the accepted responsibility boundaries; it is
not represented as an additional user vote on a finalized package ABI.

Optional validity and journey behavior need not become mandatory fields
or work in structural operations. Separate responsibilities do not imply
an additional NuGet package or runtime object for every feature.

#### Approval and scope

The explicit test-package approval was given on 2026-10-29 during the
implementation work. The prior .NET/EF-major decision remains D-014.
New third-party libraries still require their own explicit approval.
No container library, property-testing package, analyzer or benchmark
framework is selected merely because it appears in another project.

CI, workflow, release and publication remain later work. Performance
measurements are diagnostic; CPU/elapsed time, throughput, allocation and
RAM do not become hardware/load-dependent test gates.

All authored repository and project content uses US English, including code
identifiers, comments, API documentation, ADRs, guides, and human-readable
messages. German remains available for conversation and Markdown outside
project repositories. Actual protocol identifiers, machine values, and domain
test payloads keep their original form.

### Re-evaluation Triggers

- A required operation cannot be qualified on the selected package set.
- A vendor update changes a required dependency range or security patch.
- A project demonstrates a genuine test-host need outside the approved
  package family.
- A proposed dependency would reach core consumers or add a new framework.
- The user explicitly chooses another runtime or EF major line.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Official .NET and NuGet sources checked for the initial implementation version snapshot; no graph runtime qualification inferred.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: The user explicitly approved xUnit v3 package selection 4.0.2, adapter 4.0.1 and Test SDK 18.11.0, restricted to test projects. Existing .NET/EF-major acceptance remains D-014.
- 2026-11-04: The user explicitly approved BenchmarkDotNet 0.15.8 for isolated .NET 10 measurements and Microsoft.CodeAnalysis.PublicApiAnalyzers 5.6.0 as a private src-only analyzer. Neither package is a Core runtime dependency. Performance measurements remain outside ordinary tests and have no machine-dependent pass/fail gates.
- 2026-11-04: The user explicitly approved consolidating Doka.EntityFrameworkCore.MySql 10.6.3 across Graph. Qualification retains MySqlConnector 2.6.2; the external provider/driver controls remain visible. D-029 retains its proposed status; the dependency approval does not accept that whole proposal.
- 2026-11-04: D-067 records separately approved member-level API design exceptions. Other Recommended diagnostics remain enforced; this does not accept any of the 49 existing proposed records.
- 2026-11-04: The later explicit D-067 amendment replaces that exception policy with required controlled cancellation, redesigned API owners and only two CA1720 cost-selector exceptions. Other decision statuses remain unchanged.
- 2026-11-05: The user explicitly approved Doka 10.6.4 across Graph with MySqlConnector unchanged. Qualification remains on Connector 2.6.2; the native adapter's provider floor is 10.6.4. The approval does not accept D-029 or alter other decision states.
- 2026-11-06: The user clarified that repository and project content must use US English; German is reserved for conversation and Markdown outside project repositories. The project-neutral standards and repository standards were synchronized, and existing German documentation was translated without changing decision approval states or domain contracts.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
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

- [SDK selection](../../global.json), [shared build policy](../../Directory.Build.props) and [central package versions](../../Directory.Packages.props) are the concrete initial build inputs.
- [Solution](../../Doka.EntityFrameworkCore.Graph.slnx), [EF-free core project](../../src/Doka.Graph/Doka.Graph.csproj) and [core test project](../../tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj) are present. Use `dotnet build Doka.EntityFrameworkCore.Graph.slnx --configuration Release` and `dotnet test Doka.EntityFrameworkCore.Graph.slnx --configuration Release` from the repository root; actual results remain separate evidence.
- [Framework-major contract](D-014-framework-and-ef-core-baseline.md) contains FB-001-FB-006 acceptance requirements.

These present metadata/project files do not establish that the complete
provider surface exists or that its native contracts are qualified.

### Sources

- [.NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (primary source; retrieved 2026-10-29)
- [Microsoft.EntityFrameworkCore package metadata](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore) (primary source; retrieved 2026-10-29)
- [Doka.EntityFrameworkCore.MySql package metadata](https://www.nuget.org/packages/Doka.EntityFrameworkCore.MySql) (primary source; retrieved 2026-10-29)
- [Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3 package metadata](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/10.0.3) (primary source; retrieved 2026-10-29)
- [xunit.v3.mtp-off 4.0.2 package metadata](https://www.nuget.org/packages/xunit.v3.mtp-off/4.0.2) (primary source; retrieved 2026-10-29)
- [xunit.runner.visualstudio 4.0.1 package metadata](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.1) (primary source; retrieved 2026-10-29)
- [Microsoft.NET.Test.Sdk 18.11.0 package metadata](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/18.11.0) (primary source; retrieved 2026-10-29)
