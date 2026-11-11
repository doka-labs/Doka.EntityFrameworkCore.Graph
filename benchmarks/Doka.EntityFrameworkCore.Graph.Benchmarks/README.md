# Graph benchmarks

This .NET 10 executable delegates runtime and managed-allocation measurement to
BenchmarkDotNet 0.15.8. It measures the actual retained Graph candidates through
complete operations. The normal entry point lists cases without starting Docker.
No benchmark value or relative change is a test, build or CI threshold.

The ordinary measurement CLI retains BDN's generated-project build timeout,
exposed by `--buildTimeout`. The explicit xUnit smoke lane instead removes that
incidental deadline from the final merged run and case configurations. A slow
generated build is not a failed Graph operation or a performance threshold. Native readiness uses the shared explicit test policy;
the Testcontainers internal port-binding limitation remains documented in
[testing](../../docs/testing.md).

Owned benchmark databases use the shared [server resource profiles](../../docs/testing.md#owned-server-resource-profiles).
MySQL/MariaDB startup includes `MALLOC_ARENA_MAX=2` and a 2-GiB container ceiling.
Record this allocator condition with comparisons; it can affect contention and
is not a production Host default or a performance pass/fail threshold.

## Run

```sh
dotnet build Doka.EntityFrameworkCore.Graph.slnx -c Release
dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --list flat
dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --filter '*Benchmarks.DynamicReachabilityBenchmarks.*' --job short --exporters json --artifacts /tmp/doka-graph-benchmarks
DOKA_GRAPH_BENCHMARK_PROVIDER=mariadb123 dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --filter '*StructuralBenchmarks*' --job short --exporters json --artifacts /tmp/doka-graph-benchmarks
```

`--job dry` verifies that selected cases execute; its output is not a steady-state
comparison. Normal/short jobs let BDN perform warmup and repeated measurement.
Keep its raw measurements, distribution/error columns, GC/allocation output,
reported runtime/OS/CPU, selected parameters and full invocation. Record the
source revision or source-archive digest with the run. A passing build or Dry run
is not an executed representative performance result.

Native profiles use `DOKA_GRAPH_BENCHMARK_PROVIDER`, a comma-separated explicit
selection with MariaDB 12.3 as default. MariaDB/MySQL use the same pinned image
catalog and xUnit-free server owner as native tests. PostgreSQL 15-18 and SQLite
file/memory reuse the existing provider target catalog. Canonical-signature and
native dynamic-study cases retain their MySQL/MariaDB-only qualification; large
server-side 10k/100k seeding retains MySQL/MariaDB and PostgreSQL qualification.
Select matching classes for the requested provider. SQL Server remains secondary
and has no native benchmark claim in the ARM environment.

## Reference groups and bounded execution

Sixteen comparison classes expose actual `Reference` and `Candidate` benchmark
methods. `Reference` is the method baseline; both methods share the same input
parameters and logical BDN group, so BDN can report their ratio. Candidate
parameters name the requested optimization. The reference method selects the
retained reference strategy independently of that label. Identity's native
adjacency candidate compares with direct originals; compact-node/original/both
candidates compare with uncompacted native adjacency. Weighted pairs retain
the same prefetch input on both sides; Structural's `prefetch` family isolates
the prefetch comparison. Ratios therefore describe their labeled complete
configurations and should not be generalized to another parameter combination.
For representation
comparisons, targeted GlobalSetup selects the schema before creating any EF
model. Each process owns only the representation it measures.

The SCIM class measures consumer operations, with one labeled consumer baseline.
Its local-save and service-delta operations have different semantics; no ratio
pretends that one is an equivalent optimization of the other.

`--smoke` adds a pure BDN filter retaining the first declared value of each input
axis and the first explicitly selected engine. It retains both methods, not just
the reference. Strategy-name adapters are resolved once in setup before semantic
preflight, keeping parameter string parsing outside measured solver work.
The filter does not choose a job, alter validation or implement a runner:
use ordinary `--job dry` for functional execution, or `--job short` for a measured
reference/candidate pair. Omit `--smoke` to retain the complete declared matrix.

```sh
dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --smoke --filter '*' --job dry --exporters json --artifacts /tmp/doka-graph-dry
DOKA_GRAPH_BENCHMARK_PROVIDER=postgres18 dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --smoke --anyCategories Structural --job dry --artifacts /tmp/doka-graph-dry-postgres
DOKA_GRAPH_BENCHMARK_PROVIDER=sqlite-memory dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --smoke --anyCategories Structural --job dry --artifacts /tmp/doka-graph-dry-sqlite
dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --smoke --anyCategories WeightedCore --job short --exporters json --artifacts /tmp/doka-graph-weighted
dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --smoke --anyCategories Structural --job short --exporters json --artifacts /tmp/doka-graph-native
```

The default benchmark-test lane checks real BDN validators, baseline grouping,
all seventeen unsealed declarations and generated native command timeouts without
starting Docker. A separate explicit lane executes real generated-process Dry
methods for every workload class:

```sh
dotnet test tests/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests.csproj -c Release --no-build
dotnet test tests/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests.csproj -c Release --no-build --filter 'Lane=BenchmarkSmoke' -- xUnit.Explicit=only
```

Run the explicit lane from Release binaries with Docker available. Its smoke
theory disables parallel execution using xUnit's supported method-level setting,
including with the shared `ParallelMode.All` runner profile. Generated builds
therefore do not contend with each other inside that test process. Cheap
ordinary checks keep the normal parallel configuration. Smoke execution sets
`Timeout.InfiniteTimeSpan` on the final attributed run and every final case,
after BDN config merging; ordinary tests also inspect actual build partitions.
Passing the prepared run directly to BDN preserves that configuration and gives
the runner ownership of its discovered parameter instances. Caller/operator
process cancellation remains available; no performance deadline is introduced.

The lane verifies nonempty actual workload results and exact selected report
counts, without runtime/allocation pass-fail thresholds. Raw artifacts remain in the printed
temporary directory. These checks do not claim that a full parameter matrix or
another provider has been measured.

Native setup applies the shared explicit command policy using EF's public
`Database.SetCommandTimeout`. Zero means unlimited; a positive provider builder
option is used only for an explicitly positive policy. This preserves unlimited
commands even though Doka's integer options builder rejects zero. Administrative
and seed commands use the same policy. Setup does not silently inherit a
thirty-second command default.

## Comparison coverage

| Contract | Actual BDN consumer | Measured operation and retained boundary |
| --- | --- | --- |
| V01 | `IdentityLayoutBenchmarks`, `ScalabilityBenchmarks` | Direct and maintained native reads, local/Host writes and derived rebuild; full qualification/cleanup included. |
| V02 | `CanonicalSignatureBenchmarks` | Full native generated undirected signature versus maintained directed pair guard; reverse ensure and removal. |
| V03 | `IdentityLayoutBenchmarks` | Broad converted Unicode node identity versus actual compact-node maps, including complete originals and scoped equality. |
| V04 | `IdentityLayoutBenchmarks` | Broad independently named original identity versus actual compact-original maps; original-preserving path. |
| V05 | `StructuralBenchmarks`, family discovery | Visited/Current/Next versus canonical discovery worksets, temporary and installed lifetimes. |
| V06 | `StructuralBenchmarks`, `WeightedBenchmarks` | One-/two-sided exact structural paths and nonnegative cost pairs. Structural path cases keep Core traversal on both sides. |
| V07 | `WeightedBenchmarks` | Reverse versus integrated signed target relevance; finite and relevant negative-cycle queries. |
| V08 | `WeightedBenchmarks` | Completed-round Bellman-Ford versus qualified worklist, including exact witness/cycle outcomes. |
| V09 | `WeightedBenchmarks` | BigInteger versus compact lossless promotion in complete long/decimal searches; decimal promotion uses compensating extreme values. |
| V10 | `WeightedBenchmarks` | Duplicate versus indexed frontier, including the position/handle owner and final witness. |
| V11 | `StructuralBenchmarks`, `WeightedBenchmarks` | Demand versus bounded raw-source prefetch without changing admission or final cleanup. |
| V12 | `MutationInputBenchmarks` | Sync/async/projected, plain/typed finite input; two-row and 129-row spilling workloads. |
| V13 | `GeneratedReadbackBenchmarks` | Rowwise versus bounded attributed generated-original readback, repeated correlations and reference consumption across the 16-receipt boundary. |
| V14 | `DeltaBenchmarks` | Complete selected R0 pairs versus qualified old-fact reconstruction, actual changes and full net-delta consumption. |
| V15 | `JourneyBenchmarks` | Conservative versus qualified journey reductions, both time optima, constant/waiting/affine/non-FIFO profiles. |
| V16 | `SetBenchmarks` | Pair-preserving versus common reverse existence through actual Host composition. |
| V17 | `SetBenchmarks` | Direct/shared/indexed result bases, requested exact counts, forward/backward seek and owned positions. |
| V18 | `DynamicReachabilityBenchmarks`, `NativeDynamicReachabilityBenchmarks` | Existing on-demand, targeted, SV/SVA/SVC algorithms; pure 160-update stream and actual native current-view/Host-write integration remain distinct profiles. |
| Scale | `ScalabilityBenchmarks`, `ScimBenchmarks` | Shared public 10k/100k workload and the actual published SCIM mapping at 8/40 background memberships. |

`CoreWeightedBenchmarks` additionally isolates V07-V10 CPU/managed-allocation
behavior from native IO, while retaining the actual Core solvers. Sparse/dense
128/4096-node inputs produce repeated frontier improvements and signed relevance
work; full-width decimal branches exercise lossless promotion and compensation.
The source owns immutable outgoing/incoming input indexes prepared before
measurement. Those retained fixture indexes are separate from per-operation
solver allocation. The timed method includes full cost qualification where
required, relevance/relaxation, arithmetic/frontier state and final witness.
Setup checks an independently specified exact optimum; no solver is copied
into the benchmark project.

Internal candidate choices are bound by the same
[shared choice owner](../../tests/Shared/ComparisonWorkloads/GraphComparisonChoices.cs)
used by structural and weighted correctness tests. The
[large workload](../../tests/Shared/GraphScalabilityWorkload.cs)
is shared with native/provider xUnit assertions. V18 consumes the existing
[algorithm owners](../../eng/Doka.Graph.Experiments/DynamicReachability)
and [native freshness owner](../../tests/Shared/ComparisonWorkloads/NativeDynamicReachabilityStudy.cs).
No xUnit test class or independent copy of a solver is executed by BDN.

## Measurement boundaries

Each selected BDN case owns its native container/database and fixed authoritative
seed in GlobalSetup. Setup/startup/schema/seed are outside operation timing.
GlobalSetup also verifies the workload's semantic result outside measurement.
Setup failures release acquired resources and retain independent cleanup errors.
The executable returns nonzero for failed or empty requested measurements.
Invocations create ordinary Host contexts without test command interceptors or
optional Graph diagnostic collectors. Actual Graph qualification, native IO,
requested output/witness consumption and transaction rollback/disposal belong to
the measured method. Mutable invocations restore authoritative input by rollback;
native identity allocators may legitimately advance without retaining rows.
Rebuild cases include real derived population and final original-count validation.
The direct representation has no derived rebuild; its reference performs only
that original-count validation. GlobalCleanup releases the owned engine.

Warmup also warms EF/native/server caches. These are warmed workload measurements,
not cold-process, cold-model or cold-buffer-pool claims. Layout, source form,
workspace lifetime, cost/temporal profile and full operation boundaries stay
visible as parameters. Different fixture profiles/providers are not an automatic
controlled ranking. Unqualified cost combinations retain the production
fallback; signed flags do not qualify bidirectional signed search.

MemoryDiagnoser reports managed allocation/GC for the complete benchmark process
operation, including Host/EF/driver work. It does not measure database-engine
RAM, isolated Graph-only retained bytes, process peak RSS, server pages, held-row
locks or physical network traffic. Existing xUnit explicit lanes own correctness,
actual native command/row/index/transport observations and recovery controls.
Those structural facts complement BDN; they are not a second runtime sampler.

Earlier one-pass Stopwatch/GC/process samples are superseded as performance
evidence. Native table/index allocation estimates and exact logical counters
retain their labeled structural scope. ADRs state ownership and qualification
consequences; a single machine's timings or allocations never make an option
binding. Proposed ADRs remain proposed until the accountable user accepts them.

Benchmark build/discovery, Dry execution and representative measured runs are
separate evidence. This README does not claim an unexecuted case passed or
that the new measurement method selects a universal winner.

## Primary measurement sources

- [BDN compilation validation](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Validators/CompilationValidator.cs): measured declaring types must be unsealed.
- [BDN logical grouping](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Order/DefaultOrderer.cs): method baselines group by parameters and job.
- [EF Core 10.0.14 timeout setter](https://github.com/dotnet/efcore/blob/v10.0.14/src/EFCore.Relational/Storage/RelationalConnection.cs): the public runtime contract accepts zero without importing a provider builder default.
- [BDN 0.15.8 GC statistics](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Engines/GcStats.cs): the modern-runtime implementation uses total managed allocation counters; it does not attribute bytes only to Graph.
- [BDN run strategies](https://benchmarkdotnet.org/articles/guides/choosing-run-strategy.html): pilot/warmup/repetition behavior belongs to the selected BDN job.
- [BDN setup and cleanup](https://benchmarkdotnet.org/articles/features/setup-and-cleanup.html): case resources are initialized outside measured invocations.
- [BDN console arguments](https://benchmarkdotnet.org/articles/guides/console-args.html): ordinary filters, listings, jobs and exporters remain available.

Verified 2026-11-04; the pinned source is authoritative for version-specific
behavior when older narrative examples describe a different runtime.

Smoke build ownership is verified against the pinned [BDN config merge](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Running/BenchmarkConverter.cs),
[build partitioning](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Running/BenchmarkPartitioner.cs)
and [process wait](https://github.com/dotnet/BenchmarkDotNet/blob/v0.15.8/src/BenchmarkDotNet/Toolchains/DotNetCli/DotNetCliCommandExecutor.cs)
implementations (retrieved 2026-11-06).

## Optional node indexes

`NodeIndexKdBenchmarks` compares compact tree construction and nearest, radius,
and box queries with independent flat storage and linear scans.
`NodeIndexOrderedBenchmarks` compares the ordered index with independent sorted
references. Both include 256-entry and explicitly requested 100,000-entry inputs.

`NativeNodeIndexMaintenanceBenchmarks` measures an actual coordinated EF Host
save with two active synchronous indexes against the same save without indexes.
Its explicit storage parameter selects process or database ownership. Setup and
activation occur outside the measured save; correctness preflight and separate
scale tests include activation, rollback, retained-state balance, and result
verification. Full-generation maintenance reads and rebuilds the affected
population. These are not incremental logarithmic update measurements.

```sh
dotnet run --project benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks -c Release --no-build -- --anyCategories NodeIndex --job short --exporters json --artifacts /tmp/doka-graph-node-indexes
```

Use `--smoke --job dry` for executable small-case verification. A Dry report
does not establish steady-state speed or allocation rankings. Native command
activities count driver executions, not network packets or server round trips.
Record both construction and maintenance costs alongside query measurements.
