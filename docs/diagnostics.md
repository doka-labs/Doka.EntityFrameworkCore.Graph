# Graph diagnostics

Graph publishes native .NET tracing and metrics. The Host selects listeners,
sampling, collection and export; Graph adds no external collector/exporter
dependency, background queue or diagnostic database query. A numeric-listener
subscription can enable one fixed internal execution ledger for that logical
operation; the Host still owns metric collection and export.

Both sources use `Doka.EntityFrameworkCore.Graph`. The public
`GraphTelemetry.ActivitySourceName` and `GraphTelemetry.MeterName` constants
identify them without requiring access to an implementation object.

## Lifetime and categories

An activity describes an actual logical execution after its metadata-only
preflight. Constructing a graph access object, fluent query, mutation description
or support inquiry does not start an execution. Native failures and required
cleanup are inside the operation lifetime. Returning a successful result does
not imply that the Host committed its transaction.

Set composition, page plus count and child actions within an atomic mutation
group share their outer operation's diagnostic owner. Graph does not add one
activity per row, database command, search transition or group action.
Nested native database instrumentation remains available through the provider.

Streaming starts on the first enumeration demand. It includes consumer pauses
and ends after reader cleanup at EOF, failure, cancellation or early disposal.
Early disposal is reported as `disposed`, rather than a completed proof of the
whole result. The existing elapsed execution budget remains independent of
diagnostic collection.

Activity names use fixed categories:

| Family | Examples |
| --- | --- |
| Node indexes | `graph.index.refresh`, `open`, `retire`, `drop`, `read`, `count`, `page` under the same `graph.index.` prefix. |
| Queries | `graph.query.contains_node`, `reachability`, `path`, `cost_path`, `journey`, `list`, `any`, `count`, `page`, `stream`, `version` under the same `graph.query.` prefix. |
| Mutations | `graph.mutation.edge_ensure`, `edge_remove`, `edge_create`, `edge_exchange`, `edge_data`, `edge_cost`, `edge_temporal`, `node_data`, `node_lifecycle`, `instance_lifecycle`, `bulk`, `group`, `host_save` under the same `graph.mutation.` prefix. |
| Maintenance | `graph.maintenance.validate`, `plan`, `rebuild`, `online_rebuild`, `online_inspect`, `online_recover`, `initialize` under the same `graph.maintenance.` prefix. |

`host_save` applies to explicitly coordinated Graph Host saves. Ordinary EF
saves without selected Graph coordination retain their ordinary behavior.

## Metrics and dimensions

| Instrument | Kind / unit | Meaning |
| --- | --- | --- |
| `doka.graph.operations` | Counter of operations | One terminal measurement per observed logical execution. |
| `doka.graph.operation.duration` | Histogram, seconds | Monotonic observed lifetime including required cleanup and stream pauses. |
| `doka.graph.execution.scopes` | Histogram, scopes | Root budget scopes contributing to one logical numeric ledger. Their limits remain independent. |
| `doka.graph.execution.work` | Histogram, work units | Completed mechanical work, categorized by the fixed `graph.work` vocabulary. |
| `doka.graph.execution.ownership` | Histogram, records | Acquired, released, final retained and simultaneous peak logical ownership; optionally classified by `graph.role`. |
| `doka.graph.execution.capacity` | Histogram, backing slots | Graph-owned current/peak capacity, added/withdrawn slots and growth counts, classified by `graph.storage`. |
| `doka.graph.execution.magnitude` | Histogram, bytes | Maximum signed encoding size of examined exact numeric values, classified by `graph.numeric`. |

The operation instruments use the same bounded dimensions as the activity:

- `graph.operation`: one of the fixed operation names above.
- `graph.provider`: `mysql`, `postgresql`, `sqlite`, `sqlserver` or `unspecified`.
  MySQL and MariaDB share their native adapter category.
- `graph.outcome`: `completed`, `partial`, `budget_exceeded`, `cancelled`,
  `failed`, `disposed` or `incomplete` when no completed outcome was established.
- `graph.budget`, when known: `elapsed_time`, `transitions`, `retained_states`.
- `graph.rollback`, only when attached by a completed failed Graph boundary:
  `not_needed_host_usable`, `scope_rolled_back_host_usable`,
  `host_rollback_required`, `host_already_rolled_back` or `unknown`.
- `graph.cleanup_failed`, with the completed rollback facts: a Boolean.

`completed` describes completion of the requested proof, including a proved
false/no-route answer. An exploratory budget stop is `partial`; exhaustion of
an exact request is `budget_exceeded`. Cleanup failure remains a failure and
cannot become an ordinary partial result.

Numeric instruments additionally use fixed categories: `graph.ledger` is
`valid` or `invalid`; `graph.measure` selects the ownership/capacity measurement;
`graph.work`, `graph.role`, `graph.storage` and `graph.numeric` identify internal
mechanical categories. No category comes from a mapped name, identity or
application value. An invalid diagnostic ledger never changes the graph result.

The numeric listener selects one fixed ledger shared by the operation's actual
Core scopes. Completion freezes and reads that ledger only after required
cleanup. Aggregate peaks describe simultaneous owned records across those
scopes, not the sum of independent maxima. Stale asynchronous contexts cannot
reopen a closed ledger. Explicit test observations still exercise the same
accounting owners; the instrumentation now also has real public-terminal
consumers.

Record counts, backing slots and numeric encoding sizes are not measured heap
bytes, GC pressure, retained process memory or deduplicated array size. They do
not imply a performance winner. An unmeasured unlimited execution is not reported
as zero work or zero retained state. These instruments install no performance
thresholds.

## Privacy and disabled execution

Graph adds no keys, graph/mapping names, application type names, payloads,
expressions, SQL, connection settings, exception messages or exception events.
The Host's existing parent trace and baggage retain their normal .NET behavior;
Graph does not create a separate correlation store.

Without listeners, execution uses the existing task directly through a cached
static callback and value state. It creates no diagnostic observation, request
closure, retained collector or per-operation timing object. A trace listener
that samples `None`, without enabled metrics, creates no observation owner.
Source and instrument metadata are shared rather than created per context.
Sampling and listener changes are respected by later executions. A trace-only
or operation/duration-only subscription does not allocate the numeric ledger;
only an enabled execution-number instrument selects it. Its fixed arrays and
owned gate therefore stay absent from ordinary unobserved execution.

Graph retains a sampled Activity before invoking its start callbacks. If a Host
`ActivityStarted` callback throws, Graph releases that Activity and restores the
previous ambient context before native graph work begins. Cleanup also restores
the captured context when `ActivityStopped` throws. These callback failures do
not replace the graph result or its original execution exception. The framework's
listener dispatch can still be interrupted by a throwing listener; Graph does
not retry delivery or claim that every Host listener received the observation.

## Verification and sources

The common test project's `GraphTelemetryTests` checks ownership, disabled and
unsampled execution, bounded outcome/rollback dimensions and exception identity.
`GraphTelemetryPublicTests` exercises actual SQLite public terminals, native
command equality with listeners on/off, lazy streaming and atomic groups.
Callback-failure cases check direct scope ownership, actual native command context
and resumed stream disposal with throwing start/stop listeners.
`GraphTelemetryExecutionTests` exercises actual public-path numeric facts,
disabled and trace-only ledger absence, simultaneous aggregate ownership with
independent scope limits, stale contexts and throwing metric listeners. Numeric
callback failures cannot replace the original query outcome or prevent cleanup.
Measurements are diagnostic, never a hardware-dependent acceptance gate.

- [Microsoft tracing instrumentation guidance](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/distributed-tracing-instrumentation-walkthroughs):
  producer/collector ownership and reusable `ActivitySource`.
- [Microsoft metrics instrumentation guidance](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/metrics-instrumentation):
  native instrument and Host-listener behavior.
- [.NET 10 ActivitySource implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/ActivitySource.cs):
  listener presence and sampling are separate checks.
- [.NET 10 Instrument implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/Metrics/Instrument.cs):
  `Enabled` reflects an active listener subscription.
- [.NET 10 Activity implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/Activity.cs):
  ambient Activity context follows asynchronous execution context.

Primary sources checked on 2026-11-02. Executed test outcomes belong to the
current verification record; the test inventory alone is not an execution claim.
