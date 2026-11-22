# Test execution

Use the .NET 10 SDK pinned by [global.json](../global.json). Native database tests
use xUnit v3 and Testcontainers and require a running Docker engine. Server
images are pinned in the shared
[database image catalog](../docker/database-images.Dockerfile).

## Dependency update policy

[Dependabot](../.github/dependabot.yml) maintains existing NuGet dependencies,
the SDK and the shared Dockerfile catalog. Framework-aligned package families
and the SDK remain on the .NET 10 line; .NET 11 prereleases and stable versions
are excluded. Independently versioned test tools and analyzers are not globally
capped at package major 10. The .NET 10 SDK remains pinned without roll-forward.

The repository-local report tool uses the standard
[tool manifest](../.config/dotnet-tools.json), which the NuGet updater discovers.
Run `dotnet tool restore` from the repository root. Normal test execution still
does not collect coverage or invoke the report tool automatically. Dependabot
configuration adds update proposals, not a CI or release workflow.

The NestedSet coexistence project uses the published MySql adapter 10.4.0,
whose provider range `[10.7.0,10.8.0)` admits the selected Doka 10.7.0 baseline.
Its actual dependency graph selects MySqlConnector 3.0.0 and EF Core 10.0.15.
The [completed qualification](coverage.md#nestedset-1040-coexistence-completion-november-22-2026)
includes the full solution restore/build and both registration orders on all
six native profiles, without range overrides or suppressed diagnostics.

## Ordinary functional tests

```sh
dotnet build Doka.EntityFrameworkCore.Graph.slnx --configuration Release
dotnet test Doka.EntityFrameworkCore.Graph.slnx --configuration Release --no-build
```

This runs ordinary functional, failure, ownership, rollback and small online
rebuild cases. Large load runs, implementation comparisons and experimental
studies require explicit selection. Their absence from an ordinary run is not
evidence that they have passed.

The MySQL/MariaDB suite, consumer suite and NestedSet coexistence suite select
MariaDB 12.3 when `DOKA_GRAPH_TEST_TARGET` is unset. This default belongs to
the fixture resolver and applies equally to local, Rider, and direct executable
runs without a redundant project runsettings file. The portable provider suite defaults to
both SQLite forms and PostgreSQL 15, 16, 17 and 18. SQL Server remains an
explicit secondary target requiring a native x64 container host.

Run the complete native MySQL/MariaDB functional matrix in six parallel
engine-selected processes, using the same built .NET 10 test executable:

```sh
mkdir -p TestResults/native
printf '%s\n' mariadb1011 mariadb114 mariadb118 mariadb123 mysql84 mysql97 |
  xargs -P 6 -I '{}' sh -c '
    DOKA_GRAPH_TEST_TARGET="$1" dotnet artifacts/bin/Doka.EntityFrameworkCore.Graph.MySql.Tests/release/Doka.EntityFrameworkCore.Graph.MySql.Tests.dll \
      -noLogo -noColor -preEnumerateTheories -maxThreads 0.166666x \
      -result-trx "TestResults/native/$1.trx" \
      > "TestResults/native/$1.log" 2>&1
  ' sh '{}'
```

Each process owns one engine server and independent case databases. The visible
`-maxThreads 0.166666x` gives each runner approximately one sixth of the host CPU
worker count, subject to xUnit's minimum of one. This balances the aggregate
allocation while all six engines run concurrently. A single-engine run uses
the shared eight-worker database-runner limit; an operator can request fewer
workers through the explicit runner option.
The child runner's exit code reaches `xargs`; a failed test makes this command
fail, with per-engine logs and TRX results retained. The transport qualification
below distinguishes repaired driver/provider behavior from historical failures.
The separately reproduced MariaDB trigger-DDL cleanup defect is not a Connector
GUID failure; updating the driver does not establish a server-side repair.

The complete native suite includes legitimate public `ReplaceService` and
automatic EF-cache contracts. Combining all engine profiles in one process can
reach EF's process-global service-provider warning threshold. Separate engine
processes isolate those lifetimes while preserving the original assertions,
warning behavior and test bodies. No custom runner or extra test project is
required. The `all` selector remains available for discovery and bounded combined
controls; it is not the complete native automatic-EF contract qualification mode.
Consumer and coexistence suites can retain their combined target selection.

The six primary portable targets can run together in one process:

```sh
DOKA_GRAPH_PROVIDER_TARGET=all dotnet test tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Doka.EntityFrameworkCore.Graph.Providers.Tests.csproj --configuration Release --no-build
```

`DOKA_GRAPH_TEST_TARGET` accepts `mariadb1011`, `mariadb114`, `mariadb118`,
`mariadb123`, `mysql84`, `mysql97`, `all-mariadb`, `all-mysql` or `all`.
`DOKA_GRAPH_PROVIDER_TARGET` accepts `sqlite`, `sqlite-memory`, `postgres15`,
`postgres16`, `postgres17`, `postgres18`, `all`, `sqlserver` or individual
SQL Server aliases defined by `ProviderTarget`; comma-separated selections are
supported there. `all` selects the six primary portable targets, excluding
SQL Server. A result qualifies only its selected targets.
The selection drives parameterized discovery. Fixed SQLite corruption controls
retain their explicit catalog targets even in a PostgreSQL-only selection;
these two controls create no additional server container.

## Opt-in code coverage

The selected test platform remains VSTest with xUnit v3 `mtp-off`.
`coverlet.collector` is a test-only data collector; normal test commands do not
enable it. The repository-local ReportGenerator tool creates a report only
when explicitly invoked. These tools do not introduce coverage thresholds,
hardware-dependent pass/fail limits, or an automatic CI workflow.

For example, collect coverage for the ordinary solution selection and then
generate its report from the repository root:

```sh
graph_coverage_include='[Doka.Graph]*,[Doka.EntityFrameworkCore.Graph]*,'\
'[Doka.EntityFrameworkCore.Graph.MySql]*,[Doka.EntityFrameworkCore.Graph.Postgres]*,'\
'[Doka.EntityFrameworkCore.Graph.Sqlite]*,[Doka.EntityFrameworkCore.Graph.SqlServer]*'
dotnet test Doka.EntityFrameworkCore.Graph.slnx --configuration Release --no-build \
  --collect:"XPlat Code Coverage" --results-directory artifacts/coverage \
  -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=cobertura \
  "DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include=$graph_coverage_include"
dotnet tool restore
dotnet reportgenerator '-reports:artifacts/coverage/**/coverage.cobertura.xml' \
  '-targetdir:artifacts/coverage/report' '-reporttypes:Html;Cobertura'
```

The include list names the six shipping assemblies exactly; tests, samples,
benchmarks, and generated consumer programs are not shipping coverage targets.
Use a separate results directory for independently selected native profiles
when aggregating their reports. Preserve each run's actual target and selection
instead of adding overlapping test counts as distinct cases.

A generated XML file alone does not prove measurement: verify that the intended
shipping assemblies were instrumented and that real line and branch records are
present. An empty report or failed instrumentation remains a failed qualification.
Inspect the resulting report to identify meaningful behavior gaps; a coverage
percentage does not establish correctness or replace the independent numerical,
native SQL, rollback, cancellation, and ownership controls.

The [execution ledger](coverage.md) records actual completed qualification.
Its name does not mean that every historical entry was a line/branch measurement.
Changing the test platform requires a compatible coverage integration rather
than loading this VSTest collector into an MTP run. See the
[collector integration guide](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/VSTestIntegration.md)
for its platform and configuration contract.

## Migration qualification

The ordinary and optional integration projects run real scaffolded, compiled
migration chains through EF's migrator. They reuse the existing fixture and
compiler implementations; each test executable retains its own assembly-owned
server lifetimes and isolated case databases. See [migration ownership](migrations.md).

With no migration selector, both projects select the ordinary native catalog
(MariaDB 12.3 when `DOKA_GRAPH_TEST_TARGET` is unset), SQLite file and memory, and
PostgreSQL 18. To run a single family explicitly:

```sh
DOKA_GRAPH_MIGRATION_TARGET=mariadb123 dotnet test tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests.csproj --configuration Release --no-build
DOKA_GRAPH_MIGRATION_TARGET=mariadb123 dotnet test tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests.csproj --configuration Release --no-build
```

`DOKA_GRAPH_MIGRATION_TARGET` accepts comma-separated existing native/portable
aliases. `all` selects the six MySQL/MariaDB profiles, both SQLite forms, and
PostgreSQL 15 through 18; it excludes secondary SQL Server. Explicit aliases
select SQL Server on a supported x64 container host. The migration selector does
not rewrite another suite's environment or change its native selection.

The optional project references the four SafeMigrations 10.7.3 adapters only for
qualification. Its registration tests inspect actual package-generated design
references, and native cases use real runtime registration and generated
migrations. Script-generation assertions do not claim to have executed a script.
Native provider coverage requires an executed selected-target run; assembly
registration alone is insufficient.

The ordinary suite explicitly stages host-owned principal keys before populated
SQLite upgrades. It also keeps the direct one-step EF rebuild defect as an exact
negative control. The ordinary EF generator's rejection of cyclic private-table
retirement is a separate exact boundary control. Positive SQLite lifecycle
checks use SafeMigrations 10.7.3 for that optional cyclic schema and retain
populated adjacency, host data, catalogs, history and registration-order checks.
An expected ordinary-EF rejection does not qualify a successful retirement. See the
[migration boundaries](migrations.md#current-provider-limits) and the
[actual run ledger](coverage.md#responsibility-and-migration-qualification-november-9-2026).

<a id="known-external-transport-failures"></a>

## External transport qualification

The selected dependency baseline uses Doka.EntityFrameworkCore.MySql 10.7.0 and
MySqlConnector 3.0.0. Completed execution results retain their own exact package
versions in the ledger; a dependency edit alone is not native qualification.
The earlier fixed `BINARY(16)`/`byte[]` provider mapping defect is repaired in
Doka. Graph now requires exact-byte success for host and private-proof
materialization, including tracking and retry-buffered
queries. A separate public Graph scenario covers a composite graph-instance
key with a fixed-binary component, user conversion, coordinated Host save and
actual generated-model execution. It does not claim binary node/edge-key or
compact-storage qualification. See the [current integration scope](coverage.md#doka-1064-integration-2026-11-05).

The binary GUID probe calls ADO.NET directly rather than a Graph operation.
`ExecuteNonQueryAsync_AlignedNoBackslashEscapesGuidParameters_PreserveBytes`
requires exact-byte success for prepared and unprepared commands with aligned
server/driver `NO_BACKSLASH_ESCAPES` settings. Both cases must insert one row,
return the expected stored bytes and preserve the actual requested wire path.
An arbitrary exception, an accepted rejection, or either outcome interchangeably
does not satisfy the updated contract. Both cases remain ordinary executed tests.

[Issue 1692](https://github.com/mysql-net/MySqlConnector/issues/1692) was fixed by
[PR 1695](https://github.com/mysql-net/MySqlConnector/pull/1695) and is included
in the published MySqlConnector 3.0.0 release. The former 2.6.2 unprepared
error-1406 characterization remains historical evidence, not an acceptable result
for the selected driver. The test change consumes that published correction;
it is not a Graph workaround or a driver patch.

The driver's [3.0.0 version history](https://mysqlconnector.net/overview/version-history/#300)
also changes `VARBINARY(16)` raw-value materialization under `Binary16` GUID
formatting and removes experimental telemetry conventions. Fixed-binary,
variable-binary, explicit typed-reader and Graph materialization checks retain
their distinct contracts; a prepared GUID success alone does not qualify them.

### Historical Doka 10.6.3 attribution

Cause attribution corrected on 2026-11-05 for the retained qualification using
Doka.EntityFrameworkCore.MySql 10.6.3 and MySqlConnector 2.6.2. These are two
distinct failing controls per native profile: one provider mapping failure and
one Connector escaping failure. Across the six MySQL/MariaDB profiles, the
recorded pre-update matrix therefore contains six Doka failures and six Connector
failures. No test was rerun, skipped, weakened or reclassified as passing by
this documentation correction. Both controls remain ordinary tests.

| Control | Confirmed ownership and behavior |
| --- | --- |
| `GraphPrivateInstanceProofSchemaTests.InsertRangeAsync_Char36ModelOption_PreservesByteKeysUnderTheRequiredBinary16DriverTransport` | Doka provider mapping/transport defect: an accepted `byte[]` property explicitly mapped to `BINARY(16)` uses `GetFieldValue<byte[]>()` while Doka requires connection `GuidFormat=Binary16`. The ordinary EF read throws `InvalidCastException`; the expectation of the actual stored bytes is valid. |
| `GraphPrivateInstanceProofSchemaTests.AlignedNoBackslashEscapesGuidParametersPreserveBytesOnBothNativeWirePaths`, `prepared: false` | MySqlConnector escaping defect: unprepared binary GUID parameters fail with aligned server/driver `NO_BACKSLASH_ESCAPES` settings. The prepared control passes. See [issue 1692](https://github.com/mysql-net/MySqlConnector/issues/1692). |

The provider's `DefaultGuidFormat(Char36)` selects the model's GUID store
mapping; it does not change the required Binary16 connection transport or
repair the `byte[]` read expression. Connector's documented
[Binary16 contract](https://mysqlconnector.net/api/mysqlconnector/mysqlguidformattype/)
interprets fixed `BINARY(16)` as `Guid`. The failure chain is visible in the
qualified provider's immutable
[connection contract](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/0372df8dd0c77b6f04e72fa94adae837e4deba7a/src/Doka.EntityFrameworkCore.MySql/Internal/Infrastructure/MySqlConnectionContract.cs#L38)
and [byte-array mapping](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/0372df8dd0c77b6f04e72fa94adae837e4deba7a/src/Doka.EntityFrameworkCore.MySql/Internal/Storage/TypeMappings/MySqlTypeMappingSource.cs#L703).
An isolated ordinary-EF reproduction with the unchanged published provider and
Connector confirms the failure. Replacing only the diagnostic model's byte
read expression with `GetBytes` succeeds with exact stored bytes, mixed GUID
properties, tracking and no tracking. This localizes the mapping defect; it
does not qualify a production fix.

[Issue 1691](https://github.com/mysql-net/MySqlConnector/issues/1691) concerns
`VARBINARY(16)` inference, especially short values. It is separate from this
fixed `BINARY(16)` mapping failure, as clarified in the
[public investigation follow-up](https://github.com/mysql-net/MySqlConnector/issues/1691#issuecomment-6659803195).
It must not be cited as the cause or a fix for these six Doka cases. Generic
`GetFieldValue<byte[]>()` is not required to convert a `Guid` into raw bytes.

Historical execution counts, selections, dependency versions and failures in
the coverage and delivery ledgers remain unchanged. Their earlier blanket
Connector attribution is superseded by this provider/driver distinction;
historical test names may retain their earlier spelling. The passing
`DefaultBinary16TransportReproducesTheInheritedTypedByteArrayReaderLimit`
characterizes the old provider behavior, rather than proving Connector fault.
The later 10.6.4 integration replaces that old EF failure expectation with
`InsertRangeAsync_DefaultBinary16Transport_PreservesHostAndProofByteArrays`; the ordinary success
controls remain required. Its execution is recorded separately from the
historical investigation and matrices above. No change to `VARBINARY(16)`
inference is implied by the provider's fixed-binary reader correction.

## Explicit load, comparison and study lanes

| Trait | Purpose |
| --- | --- |
| `Lane=Load` | Large graph loads and query-plan/footprint observations. |
| `Lane=Comparison` | Qualified implementation alternatives checked against their reference paths. |
| `Lane=Study` | Experimental reachability strategies, including process and concurrency studies. |
| `Lane=BenchmarkSmoke` | Real generated-process BDN Dry jobs in the benchmark test project. |
| `Lane=ContainerStartup` | Fresh-process checks of actual provider, benchmark and sample client initialization. |
| `Lane=Packaging` | Inspection of already generated local shipping artifacts in the packaging test project. |

These methods use xUnit's `Explicit = true`. The default explicit mode is
`off`: xUnit reports them as not run, rather than skipped failures or passed
cases. A trait filter alone does not enable explicit execution.

For example, run only the native load lane:

```sh
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release --no-build --filter "Lane=Load" -- xUnit.Explicit=only
```

Replace `Load` with `Comparison` or `Study`; use the portable test project for its
load/comparison cases. To include ordinary and explicit cases together, omit the
trait filter and pass `-- xUnit.Explicit=on`. A filter or target selection that
finds no cases is not a successful qualification.

The executable xUnit runner offers the same selection directly after building:

```sh
dotnet artifacts/bin/Doka.EntityFrameworkCore.Graph.MySql.Tests/release/Doka.EntityFrameworkCore.Graph.MySql.Tests.dll -explicit only -trait "Lane=Load"
```

In a VSTest runsettings file the corresponding entry is
`<RunSettings><xUnit><Explicit>only</Explicit></xUnit></RunSettings>`.
Rider's native runner can differ from VSTest; use the commands above when an
explicit lane must be selected reproducibly. See xUnit's
[runsettings reference](https://xunit.net/docs/config-runsettings) and
[runner configuration reference](https://xunit.net/docs/config-xunit-runner-json).

## Benchmark execution and local packages

The [benchmark project](../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)
describes discovery, actual all-class Dry execution and measured reference/candidate
jobs. Its ordinary test project checks declarations, model qualification and
command policy without Docker. Actual generated-process smoke execution remains
explicit, and a Dry result is execution evidence rather than steady-state timing.

All six shipping projects are locally packable as `10.0.0-rc.1`. After a Release
build, pack each selected `src/<package>/<package>.csproj` using `dotnet pack`
with `--no-build --no-restore --configuration Release --output <directory>`.
Use an empty directory containing exactly one artifact per package identity:

```sh
DOKA_GRAPH_PACKAGE_DIRECTORY=/absolute/local/package-directory dotnet test tests/Doka.EntityFrameworkCore.Graph.Packaging.Tests/Doka.EntityFrameworkCore.Graph.Packaging.Tests.csproj --configuration Release --no-build --filter "Lane=Packaging" -- xUnit.Explicit=only
```

The packaging lane inspects existing artifacts; it does not recursively build,
restore or pack during ordinary tests. Private EF/core and adapter/EF ABI
boundaries use exact package-version dependencies. NuGet reports an incompatible
direct override as a dependency diagnostic; exact ranges do not make an explicit
override technically impossible. Validate a consumer with warnings as errors.
Without an actual source revision, local packages retain the approved repository
URL and portable debug symbols but claim no repository commit or SourceLink mapping.
Local packaging performs no publication or release workflow.

## Parallel execution and isolation

Native MySQL/MariaDB, portable, consumer and coexistence assemblies use xUnit's
`ParallelMode.All` and conservative scheduling. This permits parallel cases
within the same class, including individual theory rows. The shared database
runner configuration caps each process at eight workers; runner options can
explicitly request a smaller or larger allocation. Increasing that allocation
requires capacity for the additional concurrent databases and connections.
The six-engine command above uses approximately one sixth of the host CPU
count per process through `-maxThreads`; it does not multiply a full ordinary
worker allowance by six. Core and common EF retain their existing scheduling.
There is no additional fixture scheduler or time-based pass/fail threshold.

An assembly fixture lazily starts one server per selected engine. Each case
receives an independently named database or SQLite store. Shared server startup
belongs to the assembly lifetime; canceling one waiting case does not cancel
startup for other cases. Database contexts are disposed before their database.
Compatible native EF roots are shared across databases and disposed after all
owned database contexts; acquired servers are drained at assembly teardown.

Tests that modify process-wide state retain their exclusive collections.
Database-level locks and transaction assertions remain real isolation tests.
The MariaDB lock diagnostic reader retains a short serialized polling interval
because its native diagnostic cache requires a quiet interval; this does not
limit an operation's completion time.

The Explicit lanes retain functional and structural comparisons only. Runtime
and allocation measurement belongs to the separate [BenchmarkDotNet project](../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md), which never runs as part of an ordinary test invocation.
See xUnit's [parallel execution documentation](https://xunit.net/docs/running-tests-in-parallel).

The [shared runner configuration](../tests/Shared/xunit.runner.json) contains
ordinary theory and parallel settings without an implicit long-running-test
signal. Review 04 found that the previous sixty-second diagnostics mostly
reported queued cases under concurrent execution. Enable such diagnostics
explicitly for an investigation through the runner's documented options; they
do not cancel a test or establish a pass/fail time budget.
The shared file is linked by native, portable, public consumer, coexistence
and benchmark-test projects. Benchmark smoke theory rows additionally use
xUnit's `DisableParallelization = true`: only one real generated-project Dry
build runs at a time, including with `ParallelMode.All`. Ordinary cheap benchmark
checks retain the shared worker configuration. After all attributed BDN configs
have merged, the explicit smoke entry point sets the final run and case build
timeouts to `Timeout.InfiniteTimeSpan`; actual build partitions are checked.
This removes BDN's incidental 120-second generated-build deadline without
extending a performance acceptance threshold.
Core and common EF keep their existing scheduling policy.

For an explicit native investigation, the executable runner accepts:

```sh
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet artifacts/bin/Doka.EntityFrameworkCore.Graph.MySql.Tests/release/Doka.EntityFrameworkCore.Graph.MySql.Tests.dll -longRunning 60
```

`-longRunning 60` opts into reporting and implies diagnostics; it is not a
deadline. Omit it for an ordinary run. `-diagnostics` can also be selected
explicitly when runner diagnostics are needed without a long-running threshold.

The study child uses the same optional watchdog policy and is built and copied
through its project reference; Debug/Release and output-layout differences do
not select a stale helper binary.

## Timeouts and cancellation

Graph-owned test execution policy has no default stopwatch deadline:

| Setting | Unset, blank or `0` | Positive whole seconds |
| --- | --- | --- |
| `DOKA_GRAPH_TEST_COMMAND_TIMEOUT_SECONDS` | Unlimited ordinary test SQL commands. | Explicit native/EF command timeout. |
| `DOKA_GRAPH_TEST_WATCHDOG_TIMEOUT_SECONDS` | No added test watchdog or readiness deadline. | Explicit watchdog/readiness window. |

Invalid or negative values fail configuration. The watchdog must fit the .NET
runtime timer range. Configure settings before starting the test process so
fixtures and their container readiness strategies receive the same policy.
Caller cancellation remains active when no watchdog is configured. Cleanup
watchdogs use independent cancellation ownership so an already canceled
forward operation does not prevent recovery.

Timeouts that are the behavior under test remain explicit: native lock-timeout
error/rollback tests, injected timeout exceptions and deterministic manual-clock
budget tests still check those contracts. They are not incidental completion
deadlines. No elapsed-time, CPU, allocation or RAM threshold determines whether
a performance observation passes.

Product cleanup has no independent fixed 30-second aggregate limit. Mandatory
recovery can continue after forward cancellation and uses the Host's EF command
timeout, including an explicit zero; where the Host supplies no timeout, the
native command default remains applicable. Explicit cleanup cancellation is
respected where the operation exposes that contract. The test-only environment
settings are not new product configuration.

### Owned server and Docker request boundaries

All owned database factories in tests, benchmarks and samples call the shared
[container policy](../tests/Shared/Containers/GraphContainerPolicy.cs)'s
`InitializeDocker()` before constructing any Testcontainers builder. The public
`TestcontainersSettings.OS` default is decorated to retain platform path
normalization and expose the [endpoint adapter](../tests/Shared/Containers/GraphDockerEndpointConfiguration.cs).
That adapter preserves endpoint discovery, authentication, session headers and
the original client builder while selecting `Timeout.InfiniteTimeSpan` for
ordinary Docker HTTP requests. Caller cancellation remains effective. Mandatory
disposal and failure-log capture retain independent, noncancelable ownership.
There is no blanket retry of create/start/dispose requests.

Testcontainers caches clients per endpoint URI inside builder construction.
A chained `WithDockerEndpoint(...)` runs too late to replace an already cached
client. Initialization must precede the first builder in the process, including
any unrelated factory using the same URI. Graph does not replace private cache
entries. Actual-container regression tests inspect the client's effective timer;
a passing isolated adapter test is insufficient. Discovery/listing and SQLite-only
paths do not initialize Docker merely by loading the policy type.
`GetContainerLogsAsync` first inspects the container using an ordinary request;
only its subsequent stream already had an infinite request timeout upstream.
This distinction matters when collecting evidence from a slow Docker host.

The explicit `ContainerStartup` lane runs one genuine entry point per fresh
xUnit process: the portable PostgreSQL fixture, both benchmark database branches
and each of the three console samples. All processes first require an empty
client cache. Samples execute their actual `Main` with no external-connection
override. A deliberately premature builder exercises the same real provider
startup and must be rejected specifically for its retained finite client timer.
The parent requires exactly one selected, completed child case and rejects
skipped or not-run records even when the child exits successfully. It reaps owned processes and
drains output independently of forward cancellation. No test hook or cache
reflection is added to samples or shipping libraries. The native fixture and
these controls use the same test-only cache observation.

Run the two existing test assemblies separately with explicit selection:

```sh
dotnet artifacts/bin/Doka.EntityFrameworkCore.Graph.Providers.Tests/release/Doka.EntityFrameworkCore.Graph.Providers.Tests.dll -explicit only -trait "Lane=ContainerStartup"
dotnet artifacts/bin/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests/release/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests.dll -explicit only -trait "Lane=ContainerStartup"
```

The seven cases cover independent startup owners rather than duplicating the
complete engine or BDN workload matrices. Each assembly serializes these process
cases with xUnit's supported setting; an ordinary run schedules no additional
container starts for them. Their internal child-selection variable is a private
test protocol, not a Host or sample configuration option.

The native server settings are explicit and checked at startup and in tests:

| Setting | MySQL | MariaDB |
| --- | --- | --- |
| `connect_timeout`, `net_read_timeout`, `net_write_timeout`, `lock_wait_timeout` | 31,536,000 seconds | 31,536,000 seconds |
| `innodb_lock_wait_timeout` | 1,073,741,824 seconds, finite native maximum | 100,000,000, native infinity |

The general server maxima remain finite: they are not represented as disabled
or infinite. A zero is not interchangeable with infinity; MariaDB uses zero
InnoDB lock wait for no waiting. A test deliberately checking a native timeout
still applies its own session value and checks the actual error/rollback contract.
PostgreSQL's owned profile explicitly disables statement, lock and idle-in-
transaction deadlines. External sample connections are never reconfigured.

Engine-internal health watchdogs remain enabled. In particular, MariaDB's
dictionary-latch monitor can abort the whole server after an internal semaphore
wait; it is separate from SQL row-lock or query deadlines. See the pinned
[11.4.13 implementation](https://github.com/MariaDB/server/blob/mariadb-11.4.13/storage/innobase/srv/srv0srv.cc#L967)
and [12.3.3 implementation](https://github.com/MariaDB/server/blob/mariadb-12.3.3/storage/innobase/srv/srv0srv.cc#L966).
Keep the host and Docker VM awake during native qualification. Suspending a VM
is not an ordinary slow query, and removing a client timer cannot make that
environment interruption transparent. Preserve its server logs and repeat the
interrupted lane unchanged; do not disable an engine health check to turn the
interrupted run into a pass.

Unconfigurable upstream boundaries remain visible:

| Dependency path in the pinned version | Boundary |
| --- | --- |
| Docker.DotNet.Enhanced 4.3.3 ordinary request default | 100 seconds; replaced by the adapter for owned container/version/inspect/log-preflight requests |
| Testcontainers 4.16.0 endpoint autodiscovery ping | Its separate client precedes the public adapter and retains the upstream 100-second request default |
| Testcontainers port-binding discovery | Internal 15-second wait, no public configuration hook |
| Testcontainers Ryuk initialization/registration | Separate internal 60-second boundaries |

The fixture does not fork those dependencies, patch private state, or silently
retry operations to hide their outcomes. Public readiness timeout configuration
does not disable these separate upstream boundaries. Driver, daemon and runner
limits are not claimed to have disappeared.

Primary implementation references: [Docker request options](https://github.com/testcontainers/Docker.DotNet/blob/1e4015a84fa48cbcfe9002ecc4e2cf14177edc2d/src/Docker.DotNet.Handler.Abstractions/ClientOptions.cs),
[request cancellation](https://github.com/testcontainers/Docker.DotNet/blob/1e4015a84fa48cbcfe9002ecc4e2cf14177edc2d/src/Docker.DotNet/DockerClient.cs),
[endpoint client cache](https://github.com/testcontainers/testcontainers-dotnet/blob/df0f931ea92111ddd96f96fce22ff85b69a58f64/src/Testcontainers/Clients/DockerApiClient.cs),
[endpoint discovery](https://github.com/testcontainers/testcontainers-dotnet/blob/df0f931ea92111ddd96f96fce22ff85b69a58f64/src/Testcontainers/Builders/DockerEndpointAuthenticationProvider.cs),
[resource reaper](https://github.com/testcontainers/testcontainers-dotnet/blob/df0f931ea92111ddd96f96fce22ff85b69a58f64/src/Testcontainers/Containers/ResourceReaper.cs),
[MySQL server variables](https://dev.mysql.com/doc/refman/8.4/en/server-system-variables.html),
[MySQL InnoDB variables](https://dev.mysql.com/doc/refman/8.4/en/innodb-parameters.html#sysvar_innodb_lock_wait_timeout)
and [MariaDB InnoDB variables](https://mariadb.com/docs/server/server-usage/storage-engines/innodb/innodb-system-variables#innodb_lock_wait_timeout)
(retrieved 2026-11-06).

### Native deadlock fixture

The MySQL abort fixture keeps its one host conflict record and its 256 competitor
weight records in different tables. Preparation updates only the competitor's
table. Even a legal full scan cannot prematurely wait on the host conflict row.
The later two-session cycle and the smaller-host native victim assertions remain
real. An adversarial test forces the scan and observes any writer lock wait
before the intentional conflict update is dispatched, independently of the
preparation SQL text. A separately blocked ballast row proves that this observer
actually detects a premature wait and drains cancellation. Readers of
`INNODB_TRX` share the server's diagnostic gate and a 125-ms quiet interval:
the pinned [MySQL cache](https://github.com/mysql/mysql-server/blob/mysql-8.4.13/storage/innobase/trx/trx0i_s.cc#L627)
and [MariaDB cache](https://github.com/MariaDB/server/blob/mariadb-12.3.3/storage/innobase/trx/trx0i_s.cc)
require more than 100 ms since the last read before refreshing. This is cache
coordination, without an elapsed-time failure condition. MySQL's existing live
`performance_schema` observer keeps its direct path. A missing-cycle control
verifies rejection and transaction cleanup.

### Owned server resource profiles

These are nonshipping test/sample settings, not Graph Host or provider defaults.
Each owned server has a Docker memory limit and an equal memory-plus-swap limit,
so it cannot spill additional allocation into container swap. Docker's ordinary
OOM protection is not disabled. Existing port isolation and random schema
ownership remain intact.

| Family | Container memory | Main engine settings |
| --- | --- | --- |
| MySQL / MariaDB | 2 GiB | `MALLOC_ARENA_MAX=2`; InnoDB pool 128 MiB; log buffer 16 MiB; 128 connections; temporary/heap table limits 16 MiB; MySQL TempTable aggregate 32 MiB and mmap disabled; MariaDB Aria cache 16 MiB |
| PostgreSQL | 1 GiB | Shared buffers 64 MiB; work memory 1 MiB; temp buffers 1 MiB; maintenance memory 32 MiB; 128 connections |
| SQL Server, secondary target | 3 GiB | `MSSQL_MEMORY_LIMIT_MB=2048`; native x64 host required |

The native allowance covers a complete shared-server test lifetime, including
accumulated engine metadata and online-rebuild work; pool size alone does not
bound that allocation. A 1-GiB native candidate passed shorter subsets and
representative edge loads but failed full-lifetime qualification with OOM-killed
servers. It was rejected rather than treated as qualified from those shorter runs.

Newly owned native servers also set `MALLOC_ARENA_MAX=2` before process startup.
The pinned native images use glibc; the setting bounds its allocator arena count
independently of CPU count. It does not cap live allocations, thread caches or
resident bytes, and it does not replace the container memory ceiling. Live
engine accounting substantially below anonymous resident allocation motivated
this candidate for the connection/DDL-heavy test workload. It is not evidence
that all engine memory is instrumented or that every retained byte is fragmentation.
The full-lifetime qualification must still pass.

The setting is scoped to owned MySQL/MariaDB containers and never changes the
Host's environment, PostgreSQL, SQL Server or production Graph configuration.
Fewer arenas can increase allocator contention; their presence is an explicit
benchmark condition, not a general production tuning recommendation. See the
versioned GNU descriptions of [arena startup parameters](https://sourceware.org/glibc/manual/2.39/html_node/Malloc-Tunable-Parameters.html)
and [allocator concurrency](https://sourceware.org/glibc/manual/2.39/html_node/The-GNU-Allocator.html).

Owned native containers explicitly set both soft and hard `nofile` limits to
16,384 and request `open_files_limit=16384` at server startup. The eleven native
startup facts include that effective value and the retained table-cache values.
MySQL needs 8,138 descriptors for this 128-connection, 4,000-table-cache profile;
its automatic adjustment to a smaller inherited descriptor budget must not
silently alter the test configuration. Unrelated requested process limits are
preserved. This changes only owned containers, not the Host shell or Docker
daemon configuration. A daemon unable to grant the requested limit fails startup
visibly. This fixed resource profile is an execution prerequisite for repository
tests and owned sample/benchmark containers. Operators running them must provide
that environment; there is no automatically reduced profile or fallback. This
requirement does not configure an application's existing database or impose a
container limit on Graph package consumers. See the [MySQL descriptor calculation](https://dev.mysql.com/doc/refman/8.4/en/server-system-variables.html#sysvar_open_files_limit).

Other buffers and cache settings are defined once in the linked policy. MySQL's
native table-cache defaults are retained: reducing those caches caused stored
CHECK expressions to be reparsed after eviction and exposed the engine defects
already identified in the native fixture. No CHECK assertion, literal printer,
SQL mode or provider implementation is changed to hide that behavior.
The existing [native CHECK controls](../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Maintenance/GraphPrivateProofStorageTests.cs)
retain their original expectations. This engine-only sequence reproduces the
forced-reopen boundary on the pinned MySQL 8.4.13 and 9.7.4 versions in an
isolated scratch schema:

```sql
SET SESSION sql_mode = '';
CREATE TABLE GraphCheckCacheProbe (
    `Value` varchar(32) NOT NULL,
    CHECK (`Value` <> 'a''b')
);
INSERT INTO GraphCheckCacheProbe VALUES ('allowed');
SET SESSION sql_mode = 'NO_BACKSLASH_ESCAPES';
SELECT COUNT(*) FROM GraphCheckCacheProbe;
FLUSH TABLES;
SELECT COUNT(*) FROM GraphCheckCacheProbe;
```

The cached read succeeds; the read after the explicit flush raises native
syntax error 1064. A separate same-session control opening 64 unrelated tables
caused the newly lowered cache profile to reopen early, while the native
4,000/2,000 table-cache defaults retained the cached representation. The fixture
therefore removes that introduced tuning and leaves the original engine caches
in place. Neither a larger arbitrary cache nor a different SQL mode is used
to redefine the test's expected semantics.

PostgreSQL work memory is per operation and possibly per parallel worker; its
value is not a server-wide memory ceiling. The container ceiling is the total
protection, and passing representative workloads is separate evidence.

Plan host capacity before combining processes. Limits are ceilings, not reserved
RAM, and cannot prevent global OOM when their aggregate exceeds the host's
available memory. Count a server per selected engine per fixture process, not
one global server shared by every test executable. In the ordinary solution
selection, native, consumer and coexistence each own a MariaDB server and the
portable suite can own four PostgreSQL servers. The ordinary migration and
optional integration executables can each add one MariaDB and one PostgreSQL
server: five 2-GiB native ceilings plus six 1-GiB PostgreSQL ceilings total
16 GiB across eleven servers. Allow at least 2 GiB for the
Docker VM/daemon, reapers and other processes in addition to that sum, and
account separately for unrelated containers and for .NET processes on the
host. A 20-GiB Docker VM is a planning baseline for that ordinary selection,
not a performance promise or a RAM-based test assertion.

The six native engine processes alone total 12 GiB. Replacing the ordinary
native selection with those six while retaining ordinary consumer, coexistence
and both ordinary migration executables totals 26 GiB; plan a 30-GiB Docker VM before
unrelated workloads. Selecting all six engines in consumer and coexistence as
well totals 46 GiB before benchmarks, samples and reserve. Selecting `all` in
both migration executables uses twelve native and eight PostgreSQL servers
instead of their default two native and two PostgreSQL servers: include those
additional 26 GiB when combining complete selections. Each simultaneous
benchmark database or sample adds its own family's ceiling. Each secondary
SQL Server image adds 3 GiB; all three selected images add 9 GiB per process. Do not overlap complete duplicate matrices merely because
each process is individually within its limit. Smaller workers can use fewer
concurrent engine processes or selected provider batches without omitting target coverage.
Use the existing runner's `-maxThreads` and process concurrency arguments;
there is no cross-process orchestration framework.

All owned servers carry `io.doka.graph.server-policy=bounded-v1` so diagnostics
can select them without touching unrelated containers:

```sh
docker ps --filter label=io.doka.graph.server-policy=bounded-v1
docker stats --no-stream
```

Resource observations qualify only the executed load/parallel combination.
No elapsed-time, allocation or memory measurement becomes a portable performance
pass/fail threshold. Container limit enforcement and actual OOM outcomes remain
correctness/infrastructure facts. The [coverage ledger](coverage.md) distinguishes
the executed resource qualification from unexecuted combinations.

Primary resource references: [Docker memory and swap limits](https://docs.docker.com/engine/containers/resource_constraints/),
[PostgreSQL resource settings](https://www.postgresql.org/docs/18/runtime-config-resource.html)
and [SQL Server memory configuration](https://learn.microsoft.com/en-us/sql/linux/configure/environment-variables?view=sql-server-ver17)
(retrieved 2026-11-06).

## Native cleanup failure evidence

The shared native database fixture captures timestamped container stdout/stderr
when disposing an owned database fails. Capture occurs while the shared server
is still owned, before assembly teardown removes its container. The files remain
under the test executable's directory:

```text
TestResults/container-cleanup/<target>/<container-id>/<unique-capture>/stdout.log
TestResults/container-cleanup/<target>/<container-id>/<unique-capture>/stderr.log
```

The cleanup exception message includes that directory; its `Data` entry
`Doka.Graph.Testing.ContainerLogDirectory` provides the same path for tooling.
The intentional diagnostic regression deletes only its own unique capture
leaf after assertions, including assertion-failure paths. Unexpected real
cleanup failures retain their captured evidence for investigation. The deliberate
failure control also removes its empty container parent after deleting its own
unique capture. Parent removal is nonrecursive, preserves sibling captures and
stops before the profile directory.
Original cleanup exceptions retain their identity and order. A log-read or
file-write failure is appended as a separate diagnostic failure, with the
requested path retained even when capture is incomplete. The fixture password
is redacted from both saved streams. Successful database cleanup performs no
additional log reads or file writes.

Evidence collection is mandatory cleanup: it has no caller cancellation token,
new deadline or automatic retry. A failed cleanup stays failed. This preserves
evidence for incidents such as the isolated MariaDB 11.8 administration-connection
interruption; it does not establish or repair that unreproduced incident's cause.

## Qualification evidence

The [coverage ledger](coverage.md) records executed scopes and remaining
boundaries. Keep ordinary, explicit and complete results distinct, and retain
raw failures. Runtime and memory observations support engineering comparisons;
they do not establish portable speed guarantees or machine-dependent pass gates.

## Owned asynchronous work and protected cleanup

Owned asynchronous helpers, local functions and callback contracts require an
explicit final `CancellationToken`. Tests pass the framework token or the
specific operation token; an intentionally uncancelable scenario selects
`CancellationToken.None` at its entry. Framework-required test, benchmark and
lifetime signatures retain their prescribed shape. Benchmark entry points
explicitly pass `None` into token-aware helpers.

Mandatory cleanup deliberately has no token parameter. Disposal, rollback,
draining already-started work and safe reader adoption/rejection must complete
even after cancellation. A canceled wait must not abandon an owned task or
skip disposal of an acquired resource. Shared server startup keeps its own
lifetime; canceling one waiter does not cancel every test's server.

Deterministic cancellation controls cover buffered traversal, cancellation
after cursor acquisition, final-batch publication, task draining, telemetry
forwarding and asynchronous input between demands. Native reader cleanup uses
gates to prove that a canceled operation cannot abandon pending cleanup;
elapsed time is not the assertion. The
[engineering contract](engineering-standards.md#async-and-cancellation) defines
the ownership rules and the [coverage ledger](coverage.md#owned-asynchronous-work-qualification-2026-11-04)
separates current qualification from earlier matrix results.

## Shared cleanup profile

The repository `Built-in: Custom` profile is versioned in the solution's
[team-shared settings](../Doka.EntityFrameworkCore.Graph.sln.DotSettings).
It derives from the saved personal Custom profile and deliberately disables
Markdown reformatting for repository cleanup. It contains only the profile entry,
not personal machine paths or other global Rider settings. Field-to-auto-property conversion remains disabled; making
existing auto-properties getter-only is a separate retained profile operation.
Rider combines this team layer with the repository EditorConfig.

With an available approved JetBrains CLI, the source-controlled profile can be
selected explicitly without depending on a maintainer's personal settings:

```sh
cleanupcode Doka.EntityFrameworkCore.Graph.slnx \
  --settings=Doka.EntityFrameworkCore.Graph.sln.DotSettings \
  --profile="Built-in: Custom" \
  --exclude="**/*.md"
```

This is not a global tool installation instruction. Check the diff and actual
solution build after cleanup; the profile also performs supported code
transformations and is not proof of behavior preservation.
See [JetBrains team-shared settings](https://www.jetbrains.com/help/rider/Sharing_Configuration_Options.html)
(primary source; retrieved 2026-11-06).
