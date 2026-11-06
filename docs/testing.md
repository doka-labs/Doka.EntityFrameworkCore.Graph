# Test execution

Use the .NET 10 SDK pinned by [global.json](../global.json). Native database tests
use xUnit v3 and Testcontainers and require a running Docker engine. Server
images are pinned in [TestImages.Dockerfile](../tests/TestImages.Dockerfile).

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
MariaDB 12.3 when `DOKA_GRAPH_TEST_TARGET` is unset. The retained local/Rider
runsettings also select MariaDB 12.3. The portable provider suite defaults to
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
allocation while all six engines run concurrently. A single-engine run retains
the ordinary CPU-based default; an operator can adjust the explicit runner option.
The child runner's exit code reaches `xargs`; a failed test makes this command
fail, with per-engine logs and TRX results retained. Known external transport
failures remain visible; their provider/driver attribution is documented below.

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

## Known external transport failures

The current qualification uses Doka.EntityFrameworkCore.MySql 10.6.4 and the
unchanged MySqlConnector 2.6.2. The earlier fixed `BINARY(16)`/`byte[]` provider
mapping defect is repaired in Doka. Graph now requires exact-byte success for
host and private-proof materialization, including tracking and retry-buffered
queries. A separate public Graph scenario covers a composite graph-instance
key with a fixed-binary component, user conversion, coordinated Host save and
actual generated-model execution. It does not claim binary node/edge-key or
compact-storage qualification. See the [current integration scope](coverage.md#doka-1064-integration-2026-11-05).

The unprepared binary GUID escaping control from
[issue 1692](https://github.com/mysql-net/MySqlConnector/issues/1692) remains an
ordinary failing test on MySqlConnector 2.6.2; its prepared counterpart passes.
No Connector upgrade, skip, assertion relaxation or Graph workaround removes it.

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
| `GraphPrivateInstanceProofSchemaTests.Char36ModelOptionPreservesByteKeysUnderTheRequiredBinary16DriverTransport` | Doka provider mapping/transport defect: an accepted `byte[]` property explicitly mapped to `BINARY(16)` uses `GetFieldValue<byte[]>()` while Doka requires connection `GuidFormat=Binary16`. The ordinary EF read throws `InvalidCastException`; the expectation of the actual stored bytes is valid. |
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
`DefaultBinary16TransportPreservesHostAndProofByteArrays`; the ordinary success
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
within the same class, including individual theory rows. With no fixed thread
cap in the repository configuration, xUnit uses its CPU-based default; runner
options can override that choice. This CPU-based limit applies per process.
The six-engine command above explicitly divides that allocation among its
processes using `-maxThreads`; it does not multiply the ordinary CPU allowance
by six. This is a visible runner argument, not an additional fixture scheduler
or a time-based pass/fail threshold.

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
The shared file is linked only by native, portable, public consumer and
coexistence projects; Core and common EF keep their existing scheduling policy.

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

Dependency boundaries remain visible: Testcontainers 4.16.0 has an internal
15-second port-binding wait with no public configuration hook. The fixtures
configure its public readiness-wait timeout, but cannot remove that separate
upstream limit. Driver, Docker, database-server and runner behavior can impose their own limits;
this policy does not claim to remove deadlines inside those dependencies.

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
