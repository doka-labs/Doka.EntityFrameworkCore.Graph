# Deployment and recovery

## Before deployment

- The migrations of the application contain the schema of every graph
  mapping and are applied
  ([migrations](../guides/migrations.md#schema-ownership)).
- Configured private proofs are initialized and derived storage is rebuilt
  through `Maintenance()` before the first graph write over existing data.
- Every context that runs graph work uses the isolation levels that the
  [provider setup](../guides/provider-setup.md#read-and-write-isolation) lists,
  and its login may create the temporary objects or use the installed
  worktables of its routes
  ([permissions](../guides/provider-setup.md#temporary-workspaces-and-permissions)).
- `QueryDefaults` and `QueryLimits` are set as the
  [secure deployment requirements](../security/security-design.md#secure-deployment-requirements)
  list them.
- The application listens to the `ActivitySource` and `Meter` named
  `Doka.EntityFrameworkCore.Graph`, so that a failed call can be traced
  ([diagnostics](../guides/diagnostics.md)).

## Incident evidence

Before any change, save:

- the exception type, `GraphException.Code` and, for mapping failures,
  `GraphMappingException.DiagnosticCode`;
- the result of `GraphFailures.Inspect(exception)`: `Disposition`,
  `CleanupFailures` and, for an online rebuild, `OnlineRebuild`;
- the activity of the call with its `graph.operation`, `graph.outcome`,
  `graph.budget` and `graph.rollback` tags, and its trace ID;
- for an online rebuild, the result of `InspectOnlineRebuildAsync`;
- for derived storage, the `GraphValidationReport` of `ValidateAsync`.

## Routing table

| Symptom | Case |
| --- | --- |
| A write failed and `Disposition` is `HostRollbackRequired`, `HostAlreadyRolledBack` or `Unknown` | [Write ended without a usable transaction](#write-ended-without-a-usable-transaction) |
| An online rebuild failed, was cancelled or its process ended | [Online rebuild interrupted](#online-rebuild-interrupted) |
| `ValidateAsync` reports `IsValid` false | [Derived storage invalid](#derived-storage-invalid) |
| `ExecutionPrerequisiteMissing` after a deployment | [Schema or proof missing](#schema-or-proof-missing) |
| `BudgetExceeded` from requests that used to complete | [Budget reached](#budget-reached) |

## Write ended without a usable transaction

**Detect.** A graph write throws, and `GraphFailures.Inspect(exception)`
returns a `Disposition` other than `NoRollbackNeededHostUsable` or
`ScopeRolledBackHostUsable`.

**Collect evidence.** The items of [Incident evidence](#incident-evidence).

**Act.**

1. Do not commit the transaction.
2. Roll it back unless `Disposition` is `HostAlreadyRolledBack`; for
   `Unknown`, roll back as well and treat the outcome of the attempt as not
   known.
3. Discard or reload the tracked entities of the context, then repeat the
   complete attempt in a new transaction, as the
   [retry contract](../guides/provider-setup.md#retry-ownership) describes.

**Verify.** The repeated attempt completes, and a read in a new transaction
shows its effect exactly once.

## Online rebuild interrupted

**Detect.** `RebuildOnlineAsync` threw, was cancelled, or its process ended
before it returned.

**Collect evidence.** `OnlineRebuild` of the failure information, if the
exception is available, and the result of `InspectOnlineRebuildAsync`, which
reads `Activation`, `Recovery` and `RequiredPhase` without changing state.

**Act.**

1. If `Activation` or `Recovery` is `Unknown`, take no destructive action
   and keep the evidence; the
   [online rebuild guide](../guides/online-rebuild.md) explains what each
   state permits.
2. Otherwise call `RecoverOnlineRebuildAsync` with the phase runner of the
   application. It aborts an incomplete capture or completes the cleanup
   after a proved activation; it never repeats an activation.

**Verify.** `InspectOnlineRebuildAsync` reports `Recovery` as `NotRequired`, and
`ValidateAsync` reports `IsValid` true.

## Derived storage invalid

**Detect.** `ValidateAsync` returns a report with `IsValid` false.

**Collect evidence.** `Findings`, `FindingCounts`, `FindingsTruncated` and
`ValidatedAreas` of the report.

**Act.**

1. Find the cause in the findings, for example writes that bypassed Graph or
   a migration that changed graph tables.
2. Run `PlanRebuildAsync` to see what a rebuild changes, then `RebuildAsync`
   while writers pause, or `RebuildOnlineAsync` while they continue.

**Verify.** `ValidateAsync` reports `IsValid` true.

## Schema or proof missing

**Detect.** Graph operations fail with `ExecutionPrerequisiteMissing` after
a deployment.

**Collect evidence.** The exception message and the list of migrations the
database has applied.

**Act.**

1. Apply the missing migrations of the application.
2. Initialize configured private proofs and rebuild derived storage through
   `Maintenance()`, as [troubleshooting](../troubleshooting.md#a-prerequisite-is-missing)
   describes.

**Verify.** The failed operation completes.

## Budget reached

**Detect.** Exact requests fail with `BudgetExceeded`, or exploratory
requests return partial results, more often than before.

**Collect evidence.** `EffectiveLimits` and `Budget` of the exception, and
the `graph.budget` tags of the activities.

**Act.**

1. Check whether the graph grew or changed shape, for example new hubs or
   cycles, with the size of the affected requests.
2. Narrow the requests, or raise `QueryDefaults` within `QueryLimits` if the
   larger work is intended; raise `QueryLimits` only when the process and the
   database can afford it.

**Verify.** The requests complete within their limits.

## Resume criteria

Resume ordinary traffic only when:

- no transaction was committed after a `Disposition` that forbade it;
- `InspectOnlineRebuildAsync` reports `Recovery` as `NotRequired`;
- `ValidateAsync` reports `IsValid` true for the affected graphs;
- the cause is understood, or a report through the
  [security policy](../../SECURITY.md) is filed when the cause may be a
  vulnerability.
