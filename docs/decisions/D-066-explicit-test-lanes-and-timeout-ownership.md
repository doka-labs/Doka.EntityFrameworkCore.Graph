---
id: D-066
status: proposed
date: 2026-11-03
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Functional test isolation, explicit qualification lanes and timeout ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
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
`ParallelMode.All` with conservative scheduling and the CPU-based default worker
limit. The built-in scheduler bounds active cases across asynchronous test
bodies; Graph adds no competing CPU semaphore or scheduler. Exclusive collections
remain for process-wide mutations and other genuine global test state. The
CPU-based scheduling limit applies per runner process; operator overrides remain
explicit rather than an additional hidden fixture cap.

The complete native MySQL/MariaDB automatic-EF contract suite runs the same
executable in six parallel engine-selected processes. Its qualification command
explicitly supplies `-maxThreads 0.166666x` per process, dividing the host CPU
worker allocation approximately across six runners, subject to the runner's
minimum of one. Single-engine defaults stay CPU-based. This visible execution
choice uses the existing runner and adds neither a framework nor a time gate.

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

Methods for large loads, implementation comparisons and experimental studies
use `Explicit = true` and respectively `Lane=Load`, `Lane=Comparison` and
`Lane=Study`. Default execution leaves those cases not run. Explicit selection
can run one lane or all cases. Functional counterparts, small online rebuild
controls and [known external transport failures](../testing.md#known-external-transport-failures) remain ordinary tests.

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

Executed scope and residual boundaries belong in the linked coverage ledger.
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

Use the [BenchmarkDotNet measurement contract](../../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)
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

### Implementation References

- [Test execution guide](../testing.md) and [coverage ledger](../coverage.md).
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
- [Native large-load selection](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Adjacency/GraphScalabilityTests.cs)
  and [portable large-load selection](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderScalabilityTests.cs).

### Sources

- [EF Core 10.0.14 automatic service-provider cache](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore/Internal/ServiceProviderCache.cs) (primary source; retrieved 2026-11-03)
- [xUnit parallel execution](https://xunit.net/docs/running-tests-in-parallel) (primary source; retrieved 2026-11-03)
- [xUnit VSTest runsettings and explicit selection](https://xunit.net/docs/config-runsettings) (primary source; retrieved 2026-11-03)
- [Testcontainers 4.16.0 DockerContainer port-binding wait](https://github.com/testcontainers/testcontainers-dotnet/blob/4.16.0/src/Testcontainers/Containers/DockerContainer.cs) (primary source; retrieved 2026-11-03)
