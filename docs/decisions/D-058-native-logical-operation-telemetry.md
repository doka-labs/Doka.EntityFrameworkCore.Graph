---
id: D-058
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Native logical-operation telemetry and Host collection ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-058 -- Observe logical operations through native Host-owned listeners

## Context and Problem Statement

The accepted diagnostics contract requires ActivitySource and Meter, bounded
operation categories, no payload or graph identifiers and no diagnostic database
queries. Existing command diagnostics protect native execution; optional search
observations support comparisons. Neither describes the complete public logical
operation. Instrumenting providers independently would duplicate outcome and
privacy rules, while measuring every command would split composition, page/count
and atomic mutation groups into misleading operation totals.

## Decision Drivers

- One central owner of category, privacy and completed outcome rules.
- Preserve unobserved structural execution and existing native commands.
- Include reader lifetime, consumer pauses and mandatory cleanup.
- Keep sampling, collection and export under explicit Host control.
- Consume current proven rollback facts without trusting stale exception metadata.
- Avoid dependencies and per-context collectors or long-lived request references.

## Considered Options

- Native shared logical-operation producers with Host-owned collection
- Independent provider and command instrumentation as the Graph telemetry contract
- A mandatory Graph collector and exporter integration

## Decision Outcome

Chosen option: "Native shared logical-operation producers with Host-owned collection",
because the shared terminal layer can report the actual logical result and lifetime
once while leaving native transport and Host export ownership intact.

The common EF diagnostics slice owns one process-shared ActivitySource and Meter
with fixed names. It owns no DbContext, provider service, graph mapping, exporter
or retained observation queue. Each observed execution owns a small bounded scope;
static callbacks and value states preserve the original task when sources are
disabled. A sampler returning None without enabled metrics creates no observation.
Asynchronous execution starts the scope in its own execution context, preserving
the caller's ambient Activity. Streams begin on actual demand.

The producer retains a sampled Activity before calling Start. A Host start
callback can throw after .NET changes Activity.Current, and a stop callback can
throw before .NET restores it. Graph releases its owned Activity and restores
the captured context in required cleanup. It does not retry Host listener
delivery or replace the graph result with these callback failures.

A live ambient owner suppresses child operations within the same logical group,
composition and page/count lifetime. Completed/disposed scopes cannot suppress a
later independent operation through a previously captured execution context.
No operation or provider name is derived from application strings or runtime types.

Completion follows required cleanup. Exact exhaustion, explicit exploratory stops,
cancellation and early stream disposal remain distinct outcomes. Rollback/cleanup
tags are notified by the actual completed boundary and matched to its propagated
exception; an older annotation on a reused exception does not describe this call.
The temporary matching reference is cleared at completion/disposal.

Operation totals and duration retain their existing coarse contract. Enabling
an execution-number instrument additionally selects one fixed numeric ledger
for the logical operation. Actual Core scopes contribute completed work,
logical ownership, backing-slot capacities and exact-number magnitude. Their
budgets remain independent; aggregate peak means simultaneous ownership, not
the sum of separate scope maxima. Completion freezes the ledger after cleanup,
and stale asynchronous contexts cannot reopen it.

Trace-only and duration/operation-only listeners do not select this ledger.
The disabled path allocates no collector or owned recording gate. Metric
callbacks cannot replace the graph outcome. Fixed numeric categories carry no
keys, mapping/type names, SQL, messages or other application data. Record/slot
counts and numeric encoding bytes are not measured heap/RAM bytes. Unlimited
execution does not imply zero measured work or retained state. Native provider/EF
instrumentation may still create child activities under its own Host policy.

### Consequences

- Good, because all providers consume the same bounded outcome and privacy rules.
- Good, because disabled execution creates no diagnostic request closure, observer,
  timing object or export infrastructure.
- Good, because one completed logical measurement includes cleanup and consumption.
- Bad, because observed execution adds timing, category tags, asynchronous context
  ownership and listener invocation work; sampling remains a Host decision.
- Bad, because coarse bounded categories intentionally omit graph-specific labels
  and payloads that an application might otherwise want in a dashboard.
- Bad, because operation totals suppress child Graph actions inside an observed
  group; a Host requiring transport detail uses native child instrumentation.
- Bad, because a throwing Host listener can interrupt framework dispatch to
  subsequent listeners; restoring Graph ownership cannot guarantee delivery.

### Confirmation

Build the actual solution under .NET 10. Run the common test project's
`GraphTelemetryTests` and `GraphTelemetryPublicTests`; expect every selected case
to execute and pass. Verify disabled task identity, unsampled observation absence,
caller context preservation, metrics-only nesting, all budget categories, original
exception identity and stale annotation rejection. Actual SQLite public cases
must preserve native commands with listeners on/off and distinguish lazy stream
start, EOF, cancellation and early disposal. Group and page/count cases must emit
one completed logical measurement. No timing/allocation threshold is a test gate.
Adversarial started/stopped callback cases must preserve direct caller context,
the context seen by actual native commands and resumed/early-disposed streams.

These are the confirmation requirements, not a claim that a test inventory is an
executed qualification result. Current build and runtime evidence are maintained
with the product verification record.

## Pros and Cons of the Options

### Native shared logical-operation producers with Host-owned collection

- Good, because terminal and boundary owners already know the relevant execution
  facts and do not need additional graph reads.
- Good, because built-in source/listener APIs leave export choices with the Host.
- Bad, because complete stream and group lifetime coverage needs explicit shared
  terminal instrumentation rather than a single database command hook.

### Independent provider and command instrumentation as the Graph telemetry contract

- Good, because existing native command observers offer convenient transport seams.
- Good, because a provider can expose its own detailed transport measurements.
- Bad, because query/page/group counts and outcomes become duplicated provider
  rules and do not establish completion of one logical graph operation.
- Bad, because command text or mapped identifiers are easier to disclose at these
  low-level seams, contrary to the accepted bounded Graph dimensions.

### A mandatory Graph collector and exporter integration

- Good, because one integrated stack could offer a preconfigured dashboard path.
- Good, because collection policy could be managed in one library-owned service.
- Bad, because it adds dependencies, retained resources and export decisions that
  belong to the Host, including applications that request no diagnostics.
- Bad, because separate collection infrastructure does not improve the semantic
  accuracy of operation boundaries or eliminate the need for privacy rules.

## More Information

The operational schema and consumer contract are documented in
[Graph diagnostics](../guides/diagnostics.md). These source names identify optional
producers, not additional graph configuration or a new public telemetry session.

### Re-evaluation Triggers

- A new public terminal has no diagnostic consumer at its true logical boundary.
- A proposed dimension includes an application-derived label or unbounded value.
- Observed overhead requires an explicitly measured finer sampling strategy.
- A future framework baseline changes sampling or asynchronous context behavior.

### Decision History

- 2026-11-02: Decision recorded with status proposed.
- 2026-11-02: Recorded the technical mechanism. The earlier accepted
  native diagnostics and Host export contract remains binding; implementation
  authorship does not silently accept this technical refinement.
- 2026-11-03: Normalized Sources to the repository MADR profile, preserving
  the author-recorded retrieval dates, source commentary and proposed status.
- 2026-11-03: Added a genuine listener-selected public-terminal numeric consumer of the fixed Core execution ledger; retained no-listener/trace-only absence, independent budgets, simultaneous ownership, privacy and callback-failure guarantees. Final qualification is tracked separately before approval transition.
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

- [Completed numeric metric publisher](../../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphExecutionMetrics.cs), [shared Core ledger context](../../src/Doka.Graph/Execution/GraphExecutionObservationContext.cs) and [fixed ledger](../../src/Doka.Graph/Execution/GraphExecutionObservations.cs).
- [Actual public numeric and ownership controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Diagnostics/GraphTelemetryExecutionTests.cs).

- [Producer and scope owner](../../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphOperationDiagnostics.cs).
- [Public source and instrument constants](../../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphTelemetry.cs).
- [Central query dispatch](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQueryExecutor.cs).
- [Set and stream terminals](../../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQuery.cs).
- [Completed mutation boundary](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphRelationalMutationBoundaryRunner.cs).
- [Ownership and outcome tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Diagnostics/GraphTelemetryTests.cs).
- [Actual SQLite public consumer tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Diagnostics/GraphTelemetryPublicTests.cs).

### Sources

- [Microsoft tracing instrumentation guidance](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/distributed-tracing-instrumentation-walkthroughs) (primary source; retrieved 2026-11-02)
  Native library producers and separate Host collection.
- [Microsoft metrics instrumentation guidance](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/metrics-instrumentation) (primary source; retrieved 2026-11-02)
  Instrument/listener ownership and optional recording.
- [.NET 10 ActivitySource](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/ActivitySource.cs) (primary source; retrieved 2026-11-02)
  Listener presence does not imply a sampled Activity.
- [.NET 10 Instrument](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/Metrics/Instrument.cs) (primary source; retrieved 2026-11-02)
  Enabled measurement subscriptions.
- [.NET 10 Activity](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/Activity.cs) (primary source; retrieved 2026-11-02)
  Asynchronous ambient Activity ownership.
