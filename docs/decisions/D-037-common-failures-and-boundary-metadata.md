---
id: D-037
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Common graph failure classification and completed-boundary metadata"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-037 -- Share failure codes and attach completed-boundary facts

## Context and Problem Statement

The common failure contract needs one category across semantic Core, EF
mapping and query execution, while retaining precise reasons on specialized
exceptions. Native provider errors and cancellation must remain recognizable
as the original objects. A caller also needs the verified rollback/Host
disposition after an outer failure boundary completes; an inner catch cannot
establish that conclusion.

The implemented foundation provides the common hierarchy, effective budget
limits and immutable annotation mechanics. Productive mutation boundaries now
publish the completed native rollback/cleanup facts without replacing the
original exception. The initial foundation checkpoint preceded that integration;
its old component results are not evidence for later boundary changes. Technical
decision acceptance and current runtime qualification remain separate. The
complete category contract is in
[contracts](../guides/errors.md).

## Decision Drivers

- Provide one graph-owned catch/classification boundary without hiding precise
  role, budget, cost, duration, journey, mapping or query reasons.
- Preserve native/cancellation object, type, token and captured stack evidence.
- Retain the limits actually resolved for the same execution rather than
  constructing a new retry policy when failure occurs.
- Publish only final boundary facts; absence or an old annotation cannot
  establish current transaction usability.
- Keep metadata ownership bounded without a global last-error registry,
  AsyncLocal or observer callback that could change query behavior.
- Preserve the already qualified read aggregation policy during mutation work.

## Considered Options

- Common Code hierarchy and original-exception metadata
- Separate hierarchies and boundary wrappers

## Decision Outcome

Chosen option: "Common Code hierarchy and original-exception metadata", because
one category authority can coexist with exact specialized reasons and final
cleanup evidence without replacing the original failure.

The proposed choice is implemented only to its foundation boundary. A real
outer mutation consumer must still establish and publish its final facts.
Code presence and passing tests do not change this record's status.

### Consequences

- Good, because GraphException.Code has the same meaning in Core, mapping and
  query exceptions; message wording is not the classifier.
- Good, because cleanup failures can accompany an unchanged native or
  cancellation exception without flattening an unrelated Host aggregate.
- Good, because immutable EffectiveLimits retain the real failed execution's
  settings and do not allocate another execution identity.
- Bad, because callers migrating the mapping string Code must use
  DiagnosticCode; precise failure interpretation still needs the subtype.
- Bad, because snapshots allocate metadata/list storage on the failure path
  and retain cleanup objects as long as the primary is retained.
- Bad, because reused exceptions can carry stale information; inspection is
  not a live transaction check or permission to continue.
- Bad, because every productive outer boundary must gather all cleanup facts
  and prove its disposition before attaching anything.

### Confirmation

The [failure tests](../../tests/Doka.Graph.Tests/Failures/GraphFailureContractTests.cs)
exercise all declared categories, enum/null validation, precise subtype
reasons, copied ordered cleanup lists, opaque aggregates, mutation attempts,
invalid replacement and stale-inspection controls. Cancellation retains the
original object/token and captured stack prefix. A Core-local DbException
subclass tests annotation shape without claiming native rollback evidence.

The [attachment controls](../../tests/Doka.Graph.Tests/Failures/GraphFailureAttachmentTests.cs)
exercise throwing/read-only Data, unchanged original/cause/stack, exact cleanup
objects, immutable reattachment, invalid replacement and hostile identity
callbacks. The same nine cases were run against both mechanisms: the former
Data-key path failed eight at the expected Host dictionary access, while the
identity-only control passed. All nine pass with the weak-table authority.
The subsequent complete Core run passed 58,110 cases with zero failures or
skips; the seven-project Release build had zero warnings and errors. This
qualifies the annotation change, not productive native mutation publication.

The [execution tests](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.cs)
cause actual elapsed, transition and retained failures with literal resolved
limits: 20 ticks, two examinations and four retained records. They preserve
the same options object and execution owner, absent dimensions and cleanup
origin ineligibility. The
[common hierarchy tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Failures/GraphExceptionHierarchyTests.cs)
cover every current mapping/query reason and unchanged diagnostic strings.

On 2026-10-30 the Core-only foundation run passed 58,041 cases, including
60 failure-contract cases, with zero warnings/errors, failures or skips.
The later separately composed foundation run repeated Core 58,041 and common
EF 187 successfully. Its previous qualified model baseline excludes the
active adjacency/model work. Exact scope and native results are in the
[foundation ledger](../evidence/coverage.md#failure-and-native-session-foundation).
Those counts do not qualify the current whole product.

Before claiming productive mutation support, execute actual native/Host/
cancellation primary-plus-cleanup schedules. Independently establish every
disposition, preserve prior Host work where promised, and prevent receipt
publication on cleanup failure. Inspecting metadata manually attached by a
unit test is not that confirmation. Existing read aggregation/error-origin
regressions must continue to pass after integration.

## Pros and Cons of the Options

### Common Code hierarchy and original-exception metadata

- Good, because providers, EF integration and semantic algorithms share one
  graph-owned classifier while retaining their exact failure channels.
- Good, because final recovery information can be read on the original error
  without a hidden scope registry or another execution wrapper.
- Bad, because coarse InvalidData does not distinguish kind versus self rules;
  their independent messages/order and tests remain necessary.
- Good, because annotation uses exact exception identity without invoking
  Host-owned virtual Data, Equals or GetHashCode implementations.
- Bad, because failure annotations need one private weak-table entry in
  addition to their immutable snapshot; ordinary graph work creates none.

### Separate hierarchies and boundary wrappers

- Good, because each layer can retain a locally simple exception surface.
- Good, because a fresh wrapper can group a primary and cleanup list without
  carrying an old annotation when the same primary object is reused.
- Bad, because consumers need layer-specific classification paths or lose
  the accepted common category contract.
- Bad, because routine wrapping changes the exception observed by native and
  cancellation callers and can obscure independent cleanup provenance.
- Bad, because applying this uniformly would change the separately qualified
  read policy instead of binding the required mutation boundary explicitly.

## More Information

GraphException derives from InvalidOperationException and exposes get-only
GraphErrorCode Code. Unknown codes and null messages reject. Mapping errors
use ConfigurationInvalid, retain their Reason and expose GX diagnostic strings
as DiagnosticCode. Query errors retain Reason: unsupported combinations map
to OperationUnsupported, invalid requests/source identity/endpoint integrity
to InvalidData, and current prerequisite/session/cleanup reasons to
ExecutionPrerequisiteMissing. Precise cost/duration/journey exceptions and
required-reference roles remain distinct.

The Code catalog also contains lifetime, position, proof and mutation
categories. The classification alone does not establish operation-family
implementation or native qualification; their actual consumers and results
are recorded separately. Formal CLR argument/lifetime exceptions remain possible. Missing
paths, signed unbounded minima and qualified exploratory answers stay values.

Budget failures expose Budget and the actual immutable EffectiveLimits. The
scope retains its resolved GraphQueryOptions and uses itself as execution
identity. A public independently constructed failure has no such owner.
Its explicit limits are validated, not resolved on behalf of a real execution.
Exploration requires the same owner and no known cleanup origin. Metadata
attachment changes neither rule; [D-019](D-019-shared-search-budget-execution.md)
owns budget execution.

GraphFailures.Inspect(Exception) reads the one private
ConditionalWeakTable<Exception, GraphFailureInfo> by exact object identity.
Attachment and inspection never access the Host-owned virtual Exception.Data
property: a valid Host exception can throw from that getter or return a
read-only dictionary. The weak table is the sole annotation authority, not
an additional fallback store. Its keys do not keep otherwise unreachable
exceptions alive, and it does not invoke their equality or hash overrides.
It owns no context, connection or transaction and performs no IO, cleanup or
inner-exception search. GraphFailureInfo exposes get-only Disposition and CleanupFailures. Construction
copies the input list and protects the copy with a read-only wrapper; original
exception objects, their order and duplicates remain intact. This is list
immutability, not a deep freeze of mutable exception objects.

The internal AttachCompletedBoundary accepts the original Exception,
GraphRollbackDisposition and `IReadOnlyList<Exception>`. It validates/copies all
facts, then replaces its own annotation. Previously captured snapshots remain
unchanged. Only the completed outer owner may call it after all required
rollback and cleanup.
An unfinished callback, a missing annotation or old data on a rethrown error
provides no current safe-continuation promise.

| Disposition | Required established fact |
| --- | --- |
| NoRollbackNeededHostUsable | No failed-unit effects require rollback and the qualified Host boundary is usable. |
| ScopeRolledBackHostUsable | The complete protected unit was rolled back and the outer Host boundary remains usable. |
| HostRollbackRequired | The affected Host transaction/work scope requires a complete Host-controlled abort. |
| HostAlreadyRolledBack | The affected Host transaction has already aborted or rolled back. |
| Unknown | No reliable rollback or continuation conclusion is available. |

Zero graph effects alone do not prove Host usability. None of these values
repairs tracked objects or an already-invalid guard. A future mutation owner
must rethrow the captured primary, retaining stack/token, and attach additional
cleanup failures. Cleanup-only failure becomes the primary and prevents a
receipt. Lost/uncertain native transaction state cannot become a usable result
by inference. Online phase/activation/recovery metadata remains later work.

Current GraphReadCleanup and native read acquisition still aggregate independent
primary/cleanup failures while preserving both original objects. They do not
automatically publish GraphFailureInfo. This record does not flatten unrelated
Host aggregates or silently replace that read contract.

### Re-evaluation Triggers

- A productive mutation/bootstrap/Host callback boundary begins consuming the
  annotation API; qualify its complete rollback and cleanup protocol first.
- A new failure reason needs a common category or changes a precise subtype.
- A reused error is treated as fresh transaction evidence or a cleanup failure
  is lost, reordered, flattened or converted into exploratory success.
- Native cancellation/provider or exception-data behavior changes under a
  selected runtime/driver profile.
- Online rebuild gains a real failure producer requiring phase, activation
  and recovery facts beyond ordinary logical-unit disposition.

### Decision History

- 2026-10-30: Decision recorded with status proposed.
- 2026-10-30: Recorded implemented hierarchy/limit/metadata components and bounded qualification; productive mutation publication and full product integration remain pending.

- 2026-10-30: Replaced the proposed private Exception.Data key with one weak
  identity table after reproduced throwing/read-only Host Data failures;
  recorded identical-case RED/GREEN and complete Core confirmation.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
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

### Implementation References

- [Common base](../../src/Doka.Graph/Failures/GraphException.cs) and [Code catalog](../../src/Doka.Graph/Failures/GraphErrorCode.cs).
- [Immutable failure facts](../../src/Doka.Graph/Failures/GraphFailureInfo.cs), [dispositions](../../src/Doka.Graph/Failures/GraphRollbackDisposition.cs) and [inspection/attachment mechanics](../../src/Doka.Graph/Failures/GraphFailures.cs).
- [Budget exception](../../src/Doka.Graph/Execution/GraphBudgetExceededException.cs) and [actual execution owner](../../src/Doka.Graph/Execution/GraphExecutionScope.cs).
- [Mapping](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphMappingException.cs) and [query](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQueryException.cs) subtype classifications.
- [Unchanged read cleanup policy](../../src/Doka.Graph/Traversal/GraphReadCleanup.cs).
- [Core failure controls](../../tests/Doka.Graph.Tests/Failures/GraphFailureContractTests.cs), [scope controls](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.cs) and [common hierarchy controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Failures/GraphExceptionHierarchyTests.cs).
- [Contracts](../guides/errors.md) and [qualification limits](../evidence/coverage.md#failure-and-native-session-foundation).
- Actual productive writer/bootstrap/Host-proof publication remains pending;
  there is no implemented outer mutation consumer to cite.

### Sources

- [Microsoft .NET 10: ConditionalWeakTable](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.compilerservices.conditionalweaktable-2?view=net-10.0) (primary source; retrieved 2026-10-30)
- [Microsoft .NET 10: Exception.Data](https://learn.microsoft.com/en-us/dotnet/api/system.exception.data?view=net-10.0) (primary source; retrieved 2026-10-30)
- [Microsoft .NET 10: ExceptionDispatchInfo.Throw](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.exceptionservices.exceptiondispatchinfo.throw?view=net-10.0) (primary source; retrieved 2026-10-30)
