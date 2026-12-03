---
id: D-066
status: implemented
date: 2026-12-02
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Functional test isolation, explicit qualification lanes and timeout ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: [D-073]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-066 -- Explicit test lanes and timeout ownership

## Context and Problem Statement

Ordinary test selection included large graph loads, implementation comparisons
and experimental studies. Class-level scheduling limited parallel execution
although fixtures already supported separate databases on shared engines.
Incidental fixed watchdogs and ordinary SQL command defaults made completion
depend on machine load. Product recovery also introduced a separate fixed
30-second cleanup limit beyond the Host's command timeout.

The repair must preserve all functional and qualification cases, real native
failure assertions and the complete accepted product scope. MariaDB 12.3 remains
the local/Rider default. No CPU, elapsed-time, allocation or RAM threshold may
turn a performance observation into a hardware-dependent failure gate.

This record documents the implemented technical proposal for user review.
Existing implementation does not accept this record or change older ADR states.

## Decision Drivers

- Keep ordinary functional feedback independent of explicit large measurements.
- Reuse supported runner scheduling and the existing per-case database ownership.
- Preserve process-wide isolation where a test genuinely changes global state.
- Give each timeout and cancellation source an explicit owner and purpose.
- Keep failure, rollback, recovery and native isolation assertions observable.
- Avoid new product configuration, dependencies and custom runner infrastructure.

## Considered Options

- Explicit qualification lanes with shared-engine parallel functional execution
- Combine complete native automatic-EF contracts for all engines in one process
- Run every case together with class-level scheduling and fixed watchdogs
- Introduce a separate custom runner and scheduling framework

## Decision Outcome

Chosen option: "Explicit qualification lanes with shared-engine parallel functional execution",
because it separates measurement selection from functional feedback while
retaining the actual tests and using the pinned runner's existing capabilities.

Native MySQL/MariaDB, portable, consumer and coexistence assemblies use xUnit's
`ParallelMode.All` with conservative scheduling and an explicit four-worker
database-runner limit. The built-in scheduler bounds active cases across asynchronous test
bodies; Graph adds no competing CPU semaphore or scheduler. Exclusive collections
remain for process-wide mutations and other genuine global test state. The
worker limit applies per runner process; operator overrides remain explicit
rather than an additional hidden fixture cap. Core and common EF scheduling
remain unchanged. Benchmark-test processes use the same database-runner profile.

The complete native MySQL/MariaDB automatic-EF contract suite runs the same
executable in six parallel engine-selected processes. Its qualification command
explicitly supplies `-maxThreads 0.166666x` per process, dividing the host CPU
worker allocation approximately across six runners, subject to the runner's
minimum of one. Single-engine database processes use the four-worker profile.
This visible execution choice uses the existing runner and adds neither a
framework nor a time gate.

The suite's genuine public `ReplaceService` and automatic service-cache controls
create multiple valid
profiles per engine. A combined full process can reach EF's global provider-cache
warning threshold even when each engine's tests are valid. Engine-selected
processes isolate those independent lifetimes without changing assertions,
suppressing warnings, clearing the cache or adding cache-disable workarounds.
The portable primary suite remains one combined process; consumer/coexistence
selection and bounded native combined controls do not require this separation.

Fixtures lazily share one server per selected engine and allocate an independent
database per case. A fixture-owned cancellation source links to the live assembly
running lifecycle, rather than the temporary fixture-initialization context.
Cases cancel their own wait for shared startup. Teardown cancels that lifetime,
joins startup and attempts cleanup of all acquired servers before reporting
aggregated disposal failures.

Native fixture EF service roots are explicitly owned by the assembly fixture and
keyed by actual immutable options and service configuration. Compatible databases
share model and query services while their contexts and data remain independent.
The fixture disposes roots after every owned database context has ended. Ordinary contexts and
custom service profiles retain their genuine native/Graph registrations,
singleton observers and scoped replacements. Tests of EF's automatic service
cache and `ReplaceService` behavior retain the automatic path; ownership is not
implemented by suppressing warnings, disabling the cache or emulating EF's
replacement parser.

Explicit benchmark smoke theory rows additionally disable xUnit parallelization,
including under `ParallelMode.All`. Their generated builds run one at a time.
After BDN merges attributed configuration, final run and case configs select the
supported infinite build timeout; actual build partitions verify that policy.
The ordinary measurement CLI keeps its visible BDN build-timeout option. These
are execution-ownership rules, not performance pass/fail gates.

Methods for large loads, implementation comparisons and experimental studies
use `Explicit = true` and respectively `Lane=Load`, `Lane=Comparison` and
`Lane=Study`. Default execution leaves those cases not run. Explicit selection
can run one lane or all cases. Functional counterparts, small online rebuild
controls and [known external transport failures](../../tests/README.md#known-external-transport-failures) remain ordinary tests.

One shared test-only policy defaults ordinary SQL command timeouts to zero and
adds no watchdog deadline. Optional environment settings allow the operator to
request finite command/watchdog limits. Caller cancellation remains effective;
independent cleanup cancellation is not inherited from a canceled forward call.
Intentional native lock-timeout errors, injected exceptions and manual-clock
budget tests retain their original behavioral assertions.

Product cleanup has no independent fixed 30-second aggregate cancellation
source. Mandatory recovery uses independent cancellation ownership while each
command respects the Host's EF timeout, including zero, or its native default
when no Host value is set. Existing explicit cleanup-cancellation contracts
remain explicit. No new product timeout option is introduced.

### Server, request and resource ownership

The shared nonshipping [container policy](../../tests/Shared/Containers/GraphContainerPolicy.cs)
configures owned native, portable, benchmark and sample servers. SQL command
cancellation alone does not cover server handshake/network/lock limits or
Docker HTTP request timers. MySQL/MariaDB general server waits therefore use
their supported 31,536,000-second maxima; these remain finite. MariaDB's
100,000,000 InnoDB lock wait denotes infinity, whereas MySQL's 1,073,741,824
maximum remains finite. Tests of timeout behavior retain their explicit
per-session overrides and actual error/rollback assertions.

Before constructing any owned builder, explicit initialization decorates the
public `TestcontainersSettings.OS` process default. Platform normalization and
endpoint authentication remain delegated to their original owner; the endpoint
adapter selects an infinite ordinary Docker request timer. A builder constructor
already populates Testcontainers' endpoint-URI cache, so a chained endpoint
option alone is insufficient. Initialization must precede unrelated builders
using that URI as well; private cache entries are never replaced. Real-container
controls inspect the effective cached client, rather than only the adapter. Caller cancellation
remains active, and mandatory cleanup retains independent ownership. There is
no blind retry of non-idempotent lifecycle requests. Upstream autodiscovery
ping, port-binding and Ryuk initialization/registration retain their separate
unconfigurable boundaries; the precise version-specific table belongs in
[testing documentation](../../tests/README.md#owned-server-and-docker-request-boundaries).
This decision does not claim that all dependency time limits disappeared.

Fresh-process regression cases cover the actual portable provider owner, both
benchmark server branches and each sample's real console entry point. They use
the existing executable xUnit assemblies and one shared test-only cache reader.
The initial cache must be empty before the actual owner runs; observing the
Graph endpoint first could initialize it and mask a regression. One early-builder
negative control must fail that same assertion after genuine server startup.
These cases belong to an explicit `ContainerStartup` lane without a new runner,
project, dependency or sample instrumentation.

The database profiles bound total container memory and prevent extra swap:
2 GiB for MySQL/MariaDB, 1 GiB for PostgreSQL and 3 GiB for secondary SQL Server,
whose internal engine limit is 2 GiB. Compact engine buffers complement the container
ceiling. Four active database-test workers remain a parallel runner policy,
not a graph-operation or stopwatch budget. Total host capacity still requires
counting each process's owned engines; per-container caps cannot prevent global
OOM when combined allocations exceed available RAM. SQL Server retains its
native x64 qualification requirement.

Owned MySQL/MariaDB process startup additionally sets `MALLOC_ARENA_MAX=2`,
using the pinned images' glibc allocator. This bounds allocator arena count,
not bytes, after connection/DDL-heavy lifetime runs exposed a substantial gap
between engine accounting and anonymous resident allocation. It does not set a
Host environment variable or modify production Graph behavior. Fewer arenas
can trade allocation concurrency for less retention, so actual complete
lifetime qualification remains required. The supported startup parameter and
concurrency rationale come from the versioned GNU C Library 2.39 parameter
and allocator documentation listed under Sources.
Machine-specific memory samples are qualification evidence, not decision thresholds.

Owned native containers also set soft and hard `nofile` to 16,384, request the
same server `open_files_limit` and verify the effective value in startup facts.
This supplies MySQL's documented descriptor requirement without inheriting a
smaller daemon default that silently clamps its caches. Unrelated requested
limits remain intact; no Host/daemon setting is changed. A daemon unable to
honor the configured limit fails visibly instead of changing expectations.
The fixed, qualified resource profile is a prerequisite for operators executing
the repository's owned-container tests, benchmarks and samples. No alternative
reduced profile or automatic adaptation is provided. The prerequisite does not
change database support or configure Graph consumers' production databases.

MySQL table caches retain native defaults. A new low-cache optimization was
rejected after an engine-only control showed it triggered stored-CHECK reparse
errors during table reopening. Reverting that unnecessary tuning preserves
existing engine behavior without weakening CHECK tests or changing SQL modes.
The shared policy's memory ceilings, other buffers and worker bounds remain.

The native abort helper also separates competitor weight rows from the host
conflict row. This removes an optimizer-dependent preparation lock: a legal
full scan cannot visit the host-held table before the intended cycle exists.
A native lock-wait observation supplies the regression trigger, rather than
requiring the helper to finish before a wall-clock deadline.

Resource qualification uses actual server facts, Docker memory/swap settings,
OOM outcomes, representative loads and overlapping execution. It does not
promote observed time, CPU or RAM values into portable performance gates.
System-dependent measurements stay out of this decision record. The current
profile requirements and [capacity
model](../../tests/README.md#owned-server-resource-profiles) are documented
separately from the executed results.

### Consequences

- Good, because ordinary selection retains functional and failure evidence
  without automatically scheduling every large measurement or study.
- Good, because engine sharing and database isolation allow parallel cases
  without sharing their application rows or transaction ownership.
- Good, because slow execution alone cannot trip a hidden Graph-owned deadline.
- Bad, because explicit lanes require separate recorded qualification; ordinary
  results alone no longer describe the complete discovered inventory.
- Bad, because removing incidental watchdogs means a stuck dependency can require
  caller cancellation or an operator-configured diagnostic limit.
- Bad, because provider roots, singleton identities and assembly cancellation
  lifetimes require adversarial checks under parallel execution, including
  bounded combined controls and complete engine-selected native processes.

### Confirmation

Build the .NET 10 solution, enumerate current ordinary/explicit/full inventories
and reconcile every existing case with its lane. Execute the ordinary primary
provider matrix and affected explicit load/comparison/study cases on those same
binaries. Execute the complete native automatic-EF matrix with parallel
engine-selected processes and retain every process result. Check actual
overlapping engine/case activity and independent database
names; a parallel configuration file alone is not runtime confirmation.

Policy tests must cover missing, zero, positive, negative, malformed and
out-of-range settings, caller cancellation and independent cleanup ownership.
Native cleanup tests must cover temporary and installed storage with null, zero
and finite Host command timeouts and cancellation after forward dispatch.
Preserve original failure provenance, ownership release and recovery assertions.

Fixture probes must verify compatible concurrent root reuse, incompatible
singleton/service profiles, actual replacement behavior and disposal ownership.
Cancellation of one waiting case must not poison another case's shared startup;
assembly cancellation and teardown must still reach owned startup and drain
acquired resources. Retain every known provider/driver failure in the reported scope.

Executed scope is the TRX results of the CI and release runs.
This record makes no claim that a listed command has passed, that every provider
is qualified or that runtime is below a fixed duration.

## Pros and Cons of the Options

### Explicit qualification lanes with shared-engine parallel functional execution

- Good, because xUnit already provides explicit selection, per-case scheduling
  and exclusive collections; existing fixtures remain the resource owners.
- Good, because all tests stay discoverable and their execution scope is visible.
- Bad, because complete acceptance needs both ordinary and explicit results and
  correct distinction between not-run, skipped, failed and passed cases.

### Combine complete native automatic-EF contracts for all engines in one process

- Good, because a single runner can enumerate and report every selected engine.
- Bad, because legitimate independent replacement/cache profiles accumulate in
  EF's process-global cache and can trigger its provider-count warning; changing
  those tests or suppressing that warning would weaken their actual contracts.

### Run every case together with class-level scheduling and fixed watchdogs

- Good, because a single ordinary selection requests every qualification family.
- Bad, because large measurement work delays routine feedback and fixed completion
  limits can reject correct operations under unrelated machine contention.
- Bad, because class-level serialization wastes independent per-case databases.

### Introduce a separate custom runner and scheduling framework

- Good, because a dedicated runner could centrally orchestrate engine capacity,
  lane ordering and result presentation.
- Bad, because it duplicates selection and scheduling already supplied by xUnit
  and creates another lifecycle, configuration and maintenance authority.

## More Information

The test execution guide owns exact commands and settings. This ADR owns the
selection, scheduling and timeout responsibilities rather than a duplicate
command catalog. The portable suite selects both SQLite forms and PostgreSQL
15-18 by default; SQL Server stays explicit and secondary.

The policy removes Graph-owned incidental deadlines, not arbitrary limits inside
dependencies. Testcontainers 4.16.0 has a separate private 15-second port-binding
wait without a public override. Public readiness-wait configuration does not
remove it. This upstream boundary remains documented instead of being hidden
by a claim that all dependency timeouts were eliminated.

### Runtime and allocation confirmation

Use the [BenchmarkDotNet measurement contract](../../benchmarks/README.md)
for repeated .NET 10 runtime and managed-allocation evidence. xUnit supplies
structural/correctness evidence. Superseded one-shot timings and shared-process
GC/RSS samples are not authority for this choice. Existing status and user
approval history remain unchanged; benchmark implementation is not acceptance.

### Re-evaluation Triggers

- Parallel execution reveals shared-state leakage, service-profile drift
  or an assembly cancellation/cleanup ownership failure.
- A new measurement or study enters ordinary selection without a functional need.
- Actual workload evidence supports different scheduling or fixture ownership;
  compare full resource cost without introducing machine-dependent pass gates.
- A runner or Testcontainers update changes explicit selection, lifecycle,
  scheduling or the exposed timeout configuration surface.

### Decision History

- 2026-11-03: Decision recorded with status proposed.
- 2026-11-03: R-37, R-38 and R-41 repair choices documented for user review.
  Source implementation and runtime evidence do not imply acceptance of this
  record or approval of earlier ADR status changes.
- 2026-11-03: Native full-matrix qualification uses parallel engine-selected
  standard runner processes after combined automatic-EF contracts exposed the
  process-global provider-cache boundary. The feature scope and tests remain
  unchanged; this record remains proposed.
- 2026-11-03: The six-process qualification command explicitly divides CPU worker
  allocation with the existing runner's multiplier instead of multiplying the
  single-process CPU allowance by six. This records resource allocation, not a
  diagnosed transport root cause or completed runtime confirmation.

- 2026-11-07: The user explicitly accepted the fixed resource environment as an
  execution prerequisite (option A), and targeted fresh-process coverage of the
  additional startup owners (option B). This accepts those specific choices;
  it does not change this record's overall proposed status.

- 2026-11-08: Normalized source ownership and metadata to the mandatory MADR profile;
  reverified the server, client and allocator primary sources on the actual retrieval date.
  Existing recording dates, approval boundaries and proposed status remain unchanged.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
- 2026-11-28: Lowered the database-runner limit from eight to four workers. On the
  Microsoft Testing Platform the native MySQL suite failed 336 of 3,896 cases with
  "Couldn't connect to server" at eight workers and passed all 3,779 selected cases
  at four; the decision is otherwise unchanged.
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
- 2026-11-29: Updated the link to the benchmark guide, which moved to
  `benchmarks/README.md`; the decision is unchanged.
- 2026-12-02: Amended by D-073, which replaces the explicit qualification lanes
  with test projects per group; the isolation and timeout ownership remain.
  The large-load links point to the stress projects that now hold those cases.

### Implementation References

- [Test execution guide](../../tests/README.md).
- [Shared test policy](../../tests/Shared/GraphTestExecutionPolicy.cs) and
  [policy tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Storage/GraphTestExecutionPolicyTests.cs).
- [Native fixture and owned EF services](../../tests/Shared/MySql/GraphDatabaseFixture.cs)
  and [ownership probes](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Fixtures/GraphFixtureServiceOwnershipTests.cs).
- [Portable fixture](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Fixtures/ProviderDatabaseFixture.cs)
  and [consumer fixture](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/ConsumerDatabaseFixture.cs).
- [Shared runner configuration](../../tests/Shared/xunit.runner.json).
- [Common command timeout propagation](../../src/Doka.EntityFrameworkCore.Graph/Storage/Relational/GraphRelationalWorkspaceCommand.cs),
  [common cleanup probes](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Storage/GraphCleanupTimeoutContractTests.cs)
  and [native cleanup probes](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphCleanupHostTimeoutTests.cs).
- [Native large-load selection](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests/Scalability/GraphScalabilityStressTests.cs)
  and [portable large-load selection](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests/Scalability/ProviderScalabilityTests.cs).

### Sources

- [EF Core 10.0.14 automatic service-provider cache](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore/Internal/ServiceProviderCache.cs) (primary source; retrieved 2026-11-03)
- [xUnit parallel execution](https://xunit.net/docs/running-tests-in-parallel) (primary source; retrieved 2026-11-03)
- [xUnit VSTest runsettings and explicit selection](https://xunit.net/docs/config-runsettings) (primary source; retrieved 2026-11-03)
- [Testcontainers 4.16.0 DockerContainer port-binding wait](https://github.com/testcontainers/testcontainers-dotnet/blob/4.16.0/src/Testcontainers/Containers/DockerContainer.cs) (primary source; retrieved 2026-11-03)

- [Docker request timeout options at the qualified commit](https://raw.githubusercontent.com/testcontainers/Docker.DotNet/1e4015a84fa48cbcfe9002ecc4e2cf14177edc2d/src/Docker.DotNet.Handler.Abstractions/ClientOptions.cs) (primary source; retrieved 2026-11-08)
- [Docker cancellation handling at the qualified commit](https://raw.githubusercontent.com/testcontainers/Docker.DotNet/1e4015a84fa48cbcfe9002ecc4e2cf14177edc2d/src/Docker.DotNet/DockerClient.cs) (primary source; retrieved 2026-11-08)
- [Testcontainers endpoint client cache at the qualified commit](https://raw.githubusercontent.com/testcontainers/testcontainers-dotnet/df0f931ea92111ddd96f96fce22ff85b69a58f64/src/Testcontainers/Clients/DockerApiClient.cs) (primary source; retrieved 2026-11-08)
- [MySQL 8.4 server variables](https://dev.mysql.com/doc/refman/8.4/en/server-system-variables.html) (primary source; retrieved 2026-11-08)
- [MySQL 8.4 InnoDB lock timeout](https://dev.mysql.com/doc/refman/8.4/en/innodb-parameters.html#sysvar_innodb_lock_wait_timeout) (primary source; retrieved 2026-11-08)
- [MariaDB InnoDB lock timeout](https://mariadb.com/docs/server/server-usage/storage-engines/innodb/innodb-system-variables#innodb_lock_wait_timeout) (primary source; retrieved 2026-11-08)
- [Docker memory and swap limits](https://docs.docker.com/engine/containers/resource_constraints/) (primary source; retrieved 2026-11-08)
- [PostgreSQL 18 memory ownership](https://www.postgresql.org/docs/18/runtime-config-resource.html) (primary source; retrieved 2026-11-08)
- [SQL Server Linux memory configuration](https://learn.microsoft.com/en-us/sql/linux/configure/environment-variables?view=sql-server-ver17) (primary source; retrieved 2026-11-08)
- [Testcontainers public platform configuration at the qualified commit](https://raw.githubusercontent.com/testcontainers/testcontainers-dotnet/df0f931ea92111ddd96f96fce22ff85b69a58f64/src/Testcontainers/Configurations/TestcontainersSettings.cs) (primary source; retrieved 2026-11-08)
- [Testcontainers platform contract at the qualified commit](https://raw.githubusercontent.com/testcontainers/testcontainers-dotnet/df0f931ea92111ddd96f96fce22ff85b69a58f64/src/Testcontainers/Configurations/IOperatingSystem.cs) (primary source; retrieved 2026-11-08)
- [MySQL 8.4 file descriptor requirements](https://dev.mysql.com/doc/refman/8.4/en/server-system-variables.html#sysvar_open_files_limit) (primary source; retrieved 2026-11-08)
- [GNU C Library 2.39 allocator arena parameter](https://sourceware.org/glibc/manual/2.39/html_node/Malloc-Tunable-Parameters.html) (primary source; retrieved 2026-11-08)
- [GNU C Library 2.39 allocator concurrency](https://sourceware.org/glibc/manual/2.39/html_node/The-GNU-Allocator.html) (primary source; retrieved 2026-11-08)
