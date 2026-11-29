# Errors and failure information

Graph reports a failed operation with an exception that carries a stable
code, and, after a write, with information about the state the Host is left
in. An application that reacts to an error checks the code, never the message.

## Error codes

`Doka.Graph.GraphException` derives from `InvalidOperationException` and holds
one `GraphErrorCode Code`. Mapping and query failures derive from the same
base. More precise values, such as `Role`, `Budget`, `CostReason`,
`DurationReason`, `JourneyReason` or `Reason`, stay on their specific exception
types. `GraphMappingException.DiagnosticCode` keeps the `GX-*` diagnostic
string of a mapping failure next to the inherited code.

| Code | Meaning |
| --- | --- |
| `ConfigurationInvalid` | The graph definition or its Host mapping is inconsistent. |
| `RequiredReferenceMissing` | A required graph, node or edge does not exist in its scope. |
| `OperationUnsupported` | The requested operation and options have no qualified execution path. |
| `ExecutionPrerequisiteMissing` | A required runtime Host, session, schema or initialized proof is missing. |
| `BudgetExceeded` | An exact query could not complete within its effective budget. |
| `LifetimeExpired` | A scope-bound source or value is used after its declared lifetime. |
| `InvalidPosition` | A page position has an invalid format, value, version or query binding. |
| `InvalidVersionProof` | An imported version proof has an invalid format, value, role or binding. |
| `InvalidData` | Graph data violates its declared value or semantic contract. |
| `ResultNotRepresentable` | An established exact result does not fit its declared output type. |
| `MutationRejected` | A mutation was rejected for a separately reported reason. |

Some outcomes are values, not errors: no route, an unbounded signed minimum
and an exploratory result. Formal argument and lifetime errors can keep their
.NET exception types, and native database errors and cancellation are not
wrapped in `GraphException`.

## Budgets

`GraphBudgetExceededException.EffectiveLimits` holds the resolved
`GraphQueryOptions` after the call options, the Host defaults and the Host
caps were combined, including dimensions without a limit. It describes the
limit that stopped the query; it grants no retry allowance.

## State after a failed write

`GraphFailures.Inspect(exception)` returns the `GraphFailureInfo` attached to
that exception, or `null`. It performs no IO, rollback or search through inner
exceptions.

| `Disposition` | Meaning |
| --- | --- |
| `NoRollbackNeededHostUsable` | No effect of the failed unit needs a rollback; the Host transaction stays usable. |
| `ScopeRolledBackHostUsable` | The complete protected unit was rolled back; the Host transaction stays usable. |
| `HostRollbackRequired` | The Host transaction or work scope needs a complete abort under Host control. |
| `HostAlreadyRolledBack` | The Host transaction has already been rolled back or aborted. |
| `Unknown` | No reliable conclusion about rollback or continuation is available; take no destructive action. |

`CleanupFailures` lists the cleanup errors in their order, next to the
original exception. `OnlineRebuild` describes a failed online rebuild phase,
including whether its activation committed; the
[online rebuild guide](online-rebuild.md) explains the recovery.

Single mutations, atomic groups, coordinated Host saves and online
maintenance attach this information after all rollback and cleanup are done.
An exception without it promises no safe continuation, and information on a
reused or rethrown exception does not describe the current transaction.

Read cleanup keeps both errors: when a read and its cleanup fail
independently, the result can be an `AggregateException` with both.

## Related decisions

- [D-037 Common failures and boundary metadata](../decisions/D-037-common-failures-and-boundary-metadata.md)
- [D-002 Shared search resource accounting](../decisions/D-002-shared-search-resource-accounting.md)
