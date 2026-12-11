---
id: D-033
status: implemented
date: 2026-12-11
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Test-only MariaDB container ownership, isolated native databases and local MariaDB 12.3 default"
supersedes: []
superseded-by: []
amends: []
amended-by: [D-077]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-033 -- Use assembly-owned Testcontainers and default local tests to MariaDB 12.3

## Context and Problem Statement

Native graph acceptance must execute the actual Doka provider and MariaDB
server without sharing test data or depending on an unowned developer
database. Repeatedly starting a server for each case is unnecessary when
one assembly-owned server can host a uniquely owned database per test.

Dominic explicitly requested Testcontainers following the ownership and
isolation patterns of the Doka, SafeMigrations and NestedSet projects, and
MariaDB 12.3 LTS as the normal local/Rider target. The required four-line
MariaDB matrix remains an explicit selection. This is a test-infrastructure
decision; production graph connections and transactions stay host-owned.

## Decision Drivers

- Exercise exact repository-pinned native images through the actual provider.
- Share server startup within one assembly while isolating every test database.
- Use official module readiness, random ports and normal Resource Reaper behavior.
- Retain startup ownership and attempt cleanup after partial failure.
- Make the local 12.3 target predictable without overwriting explicit matrix choice.
- Allow independent classes to run concurrently with a bounded test-runner load.
- Keep the new dependency test-only and avoid a custom Docker CLI lifecycle.

## Considered Options

- Assembly-owned MariaDB Testcontainers with per-test databases and a 12.3 default
- Custom Docker CLI fixture with manually managed process/container state
- Require a pre-existing shared local MariaDB service

## Decision Outcome

Chosen option: "Assembly-owned MariaDB Testcontainers with per-test databases and a 12.3 default", because
it combines official server lifecycle handling with explicit local ownership,
isolated data and reproducible target selection.

Centrally pin `Testcontainers.MariaDb` 4.16.0 and reference it only from the
native test project for the original qualification. Read the pinned MariaDB
images from the repository's
embedded `docker/database-images.Dockerfile`; do not maintain another image list
inside the fixture. Native xUnit v3 assembly fixtures own lazy per-target
server tasks, and each test database receives a new GUID-based name claimed
by unconditional CREATE success. There is no cross-run resource reuse.

Use the module's MariaDB readiness and random published port, restricted to
loopback by the fixture. Retain the default Resource Reaper. The shared target
resolver supplies the ordinary MariaDB 12.3 default when
`DOKA_GRAPH_TEST_TARGET` is unset. This applies to Rider, VSTest, and direct
executable runs without a project runsettings dependency. Explicit target
selection remains authoritative; `all-mariadb` retains the full MariaDB matrix.

### Consequences

- Good, because every native case owns its data while server startup is
  shared once per selected target within the test assembly.
- Good, because ordinary local runs select the current chosen LTS line and
  explicit target/matrix invocations remain reviewable and reproducible.
- Good, because module readiness and Resource Reaper reduce custom lifecycle
  code without weakening explicit fixture cleanup.
- Bad, because native tests require a working container runtime and the
  selected pinned images; offline model tests do not replace them.
- Bad, because four selected engines still consume server resources and
  concurrency/isolation failure paths need their own exercised evidence.

### Confirmation

Reproduce the recorded local direct profile with
`dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release`.
Expect one selected target, actual server 12.3.4 and separately owned
databases. Graph-terminal checks require narrow reads and closed readers;
the intentional entity-read observer control requires positive construction
and materialization counts. Run the same command with
`DOKA_GRAPH_TEST_TARGET=all-mariadb` and expect the same profile on 10.11.20,
11.4.14, 11.8.10 and 12.3.4. An invalid alias must fail explicitly rather
than selecting another engine. Inspect recorded actual server facts and
commands instead of inferring execution from image names.

On 2026-10-29 the expanded default native run passed 227/227 and the matrix
passed 908/908, 227 per selected engine, with no failures or skips. The
six-project Release build had zero warnings/errors. Only three native test
files changed; production/EF source stayed unchanged. Earlier EF 151/151 and
core 56,589/56,589 runs are retained baselines, not rerun with this native
verification. An earlier package audit found no known
vulnerable packages in those six projects. These runs include actual selected
recursive, temporary and installed execution, path/identity/filter/view/budget
profiles, workspace fault controls, fresh captured-value reuse and temporal
structural isolation. The added defined profiles cover a wide/deep graph on
three routes, overlap and controlled elapsed-time pauses, physical principal
negatives, scoped/filtered host projections, three pooled rentals, native
physical continuation and charset/generated-model parity. Fourteen added
cases per engine cover same-running-search view interference, public
exploration cancellation/native failure and tight position ownership. They do not
establish all mappings/options, mutations, journeys or performance. The
recorded teardown inspection found no containers with this suite's ownership
label; that observation is not proof of every possible fixture failure path.
The CLI default is observed, and a Rider run of all solution tests passed.

The first native attempt exposed a fixture decoder error: MariaDB 12's
`read_only` is an enum, while older lines expose a boolean value. The fixture
now reads `CAST(@@global.read_only AS CHAR)` and retains the raw mode; all
four subsequent population cases passed. This was a fixture compatibility
failure, not evidence of a graph-query defect or complete server-mode
qualification.

A positive observer control passed with two separately owned databases,
each recording exactly one intentional host construction and materialization.
That is counter-isolation evidence for the tested reads, not a concurrent
fixture lifecycle or race test.

Further adversarial confirmation must exercise concurrent independent
test databases, partial startup/schema failure, cancellation during startup,
drop failure and multiple cleanup failures. Expect all acquired owners to
receive cleanup attempts, preserved primary plus cleanup failures, no
adoption/deletion of unrelated resources and no unrelated pool clearing.
Joining an already failed startup must not report that original startup
exception again as a new disposal failure. The fixture cleanup diagnostics,
lifetime and service ownership tests cover these cases. Executed Graph workspace
cleanup/fault controls belong to D-031's native operation profile; they do
not substitute for Testcontainers startup/teardown failure injection.

## Pros and Cons of the Options

### Assembly-owned MariaDB Testcontainers with per-test databases and a 12.3 default

- Good, because official module behavior and native assembly lifetime avoid
  repeatedly starting one server per class or case.
- Good, because per-test databases preserve independence between classes
  without disabling all parallel execution.
- Bad, because startup and teardown must still track partial ownership and
  cannot rely solely on a framework disposing failed initialization.

### Custom Docker CLI fixture with manually managed process/container state

- Good, because direct CLI control exposes every Docker option and can avoid
  an additional test-library reference.
- Bad, because process management, readiness, endpoint lookup and partial
  cleanup would duplicate lifecycle behavior already provided by the module.
- Bad, because retained names/ports or cross-run containers make concurrent
  runs and stale-state failures harder to isolate.

### Require a pre-existing shared local MariaDB service

- Good, because developers with a suitable running server avoid container
  startup during a test run.
- Bad, because server version/configuration and cleanup ownership are external
  to the test assembly and may drift from the selected profile.
- Bad, because a shared schema risks cross-test/run interference and weakens
  reproducible fresh-database acceptance.

## More Information

The selected aliases are `mariadb1011`, `mariadb114`, `mariadb118` and
`mariadb123`. Their exact tags and digests live in one embedded image
catalog. `DOKA_GRAPH_TEST_TARGET=all-mariadb` chooses all four; an unset or
blank selection resolves to `mariadb123`. The fixture verifies the actual
server version against the selected profile and records page size, row
format, character set, collation, isolation, SQL mode and raw read-only mode.
The 12.3 LTS designation does not make its snapshot settings equivalent to
older lines; query/read-view acceptance must inspect actual native behavior.

The assembly owns `ConcurrentDictionary<string, Lazy<Task<...>>>` server
entries. Register ownership before awaiting startup, retain a bounded startup
timeout and dispose a partially created container inside its failing startup
path. Assembly cleanup joins started tasks and attempts every successfully
acquired server after attempting remaining databases. A failed startup has
already reported its cleanup result; merely rejoining it is not a second
cleanup error.

Each database owns its created contexts and exact opt-in connection-pool
keys. Dispose contexts, clear only those pools and drop only that freshly
claimed database, attempting other cleanup after any individual failure.
Pooling is off by default. This isolation belongs to the test fixture and
does not authorize production Graph to dispose host contexts/connections,
change reset options, clear host pools or commit host work.

The runner uses collection mode, conservative scheduling and at most four
test threads. Cases within a class serialize under ordinary collection
semantics; independent classes can overlap. The assembly fixture itself
does not disable parallelism. A test-runner cap is not a Docker CPU/memory
limit or a demonstrated throughput result.

Project-local runsettings are a convenience for ordinary Rider/dotnet test
execution. Explicit `RunSettingsFilePath` and an existing target selection
take precedence over that project default. The resolver fallback keeps the
ordinary choice consistent for other runners. Checking the actual Rider
runner and every injected failure path remains part of confirmation before
this record could advance to `implemented`.

### Re-evaluation Triggers

- The chosen MariaDB LTS or required matrix changes through an explicit decision.
- A Testcontainers or xUnit update changes readiness, disposal or parallelism.
- Rider, VSTest, or a direct executable disagrees on the shared target fallback
  or an explicitly selected environment target.
- Simultaneous runs expose resource collisions, data leakage or cleanup gaps.
- The observed server load requires a measured change to the runner's cap.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: Dominic explicitly requested Testcontainers and the local/Rider
  MariaDB 12.3 LTS default, retaining an explicit four-target matrix.
- 2026-10-29: Recorded successful default and four-target population checks,
  the corrected read-only-mode fixture decoder and the remaining IDE,
  concurrency and injected-cleanup confirmation.
- 2026-10-29: Verified 29 direct cases on the default and 116 in the four-target
  matrix, including the positive two-database observer control; actual Rider
  GUI, concurrent lifecycle and injected-cleanup evidence remain pending.
- 2026-10-29: Verified 160 native cases on the local default and 640 in the
  four-target matrix. Retained actual Rider GUI and injected/concurrent fixture
  lifecycle confirmation as separate pending evidence.
- 2026-10-29: Verified 213 native cases on the default and 852 in the matrix,
  with no suite-owned containers remaining in the recorded inspection.
  Retained actual Rider GUI and unexercised fixture-lifecycle failure paths
  as separate confirmation; status remains accepted.
- 2026-10-29: Verified the test-only expansion to 227 native cases on the
  default and 908 in the matrix. Retained the earlier EF/core execution
  baselines separately and preserved accepted status.

- 2026-11-19: Kept the accepted MariaDB default and isolation contract while moving image ownership
  to the shared catalog and the default to the common resolver; project runsettings are no longer
  required.
- 2026-11-29: Confirmed by a Rider run of all solution tests (110,771 elements,
  none explicit) reported passing by the decision-maker, and by the CLI runs of
  this date on the default MariaDB 12.3 target and all six MySQL and MariaDB
  engines with no failures.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Updated the expected server versions to the current MariaDB patch
  releases of the pinned images; the decision is unchanged.
- 2026-12-11: D-077 amended this decision: the fixtures read the pinned images
  from the `image:` of the services in `docker/compose.yml`;
  `docker/database-images.Dockerfile` is removed. The Decision Outcome above
  describes the replaced image source.

### Implementation References

- [Central test dependency](../../Directory.Packages.props),
  [native test project](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj)
  and [locked test graph](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/packages.lock.json).
- [Pinned image catalog](../../docker/compose.yml)
  and [target resolver](../../tests/Shared/MySql/MariaDbTarget.cs).
- [Module container owner](../../tests/Shared/MySql/MariaDbGraphServer.cs)
  and [assembly/database lifecycle and parallelism](../../tests/Shared/MySql/GraphDatabaseFixture.cs).
- [Shared default-target resolver](../../tests/Shared/MySql/MariaDbTarget.cs)
  and [shared runner configuration](../../tests/Shared/xunit.runner.json).
- [Native direct acceptance](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphDirectReadTests.cs),
  [admission/observer controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs)
  and [command/materialization observations](../../tests/Shared/MySql/NativeCommandProbe.cs).
  The broader native and failure-injection confirmation remains pending.

### Sources

- [Testcontainers MariaDB module 4.16.0](https://raw.githubusercontent.com/testcontainers/testcontainers-dotnet/4.16.0/src/Testcontainers.MariaDb/MariaDbBuilder.cs) (primary source; retrieved 2026-10-29)
- [Testcontainers best practices](https://dotnet.testcontainers.org/api/best_practices/) (primary source; retrieved 2026-10-29)
- [xUnit shared context and assembly fixtures](https://xunit.net/docs/shared-context) (primary source; retrieved 2026-10-29)
- [xUnit collection parallelism](https://xunit.net/docs/running-tests-in-parallel) (primary source; retrieved 2026-10-29)
- [JetBrains project-local test environment settings](https://youtrack.jetbrains.com/projects/RSRP/articles/SUPPORT-A-2390/How-to-configure-Test-Runner-Environment-Variables-for-Unit-Test-projct-in-JetBrains-Rider) (primary source; retrieved 2026-10-29)
- [MariaDB 12.3 LTS announcement and snapshot default](https://mariadb.org/mariadb-server-12-3-lts-released/) (primary source; retrieved 2026-10-29)
- [MariaDB read-only variable and versioned modes](https://mariadb.com/docs/server/server-management/variables-and-modes/server-system-variables#read_only) (primary source; retrieved 2026-10-29)
