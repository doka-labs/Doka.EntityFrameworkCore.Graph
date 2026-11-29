---
id: D-001
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Ownership and lifetime of qualified graph mapping metadata"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-001 -- Bind mapping metadata ownership to model and execution lifetimes

## Context and Problem Statement

Graph assigns semantic roles to existing EF sources and mapped values.
Queries, mutations, maintenance, capability reporting, and provider translation
use the same roles. The accepted direction requires role resolution per EF
model rather than mapping reflection per edge. A concrete graph instance is
bound separately from its definition and creates no EF model cache variant
of its own.

A reusable description can save memory and keep shared rules together. It can
also unintentionally retain the first DbContext, its tenant value, a request
expression, or a reader. Conversely, completely resolving roles again for
every call would conflict with the goal of lightweight normal operation.
The decision concerns the lifetime of the Graph-owned description and its
dependent objects, rather than a specific cache implementation.

EF documents both model caching and differently configured models for the
same context type. Global filters can use current context data. Pooled
contexts are reused across multiple uses. These primary sources establish
the necessary distinctions; they do not prove that Graph lifetime management
has already been implemented.

The following technical elaboration preserves the domain contracts already
accepted. The record proposes their concrete ownership and lifetime
boundaries. It neither implements a cache nor confirms the runtime or memory
behavior of the example sources.

## Decision Drivers

- Provide roles and shared value contracts once for the qualified
  model/definition combination.
- Reuse without a new model variant per instance, query, budget, or active
  host unit of work.
- No Graph-owned long-lived roots for short-lived host or request objects,
  and no frozen tenant/source values.
- Preserve native key, converter, comparer, filter, and provider semantics.
- Describe ownership and execution authorization unambiguously, including
  context pooling, asynchronous streams, errors, and cancellation.
- Separate shared descriptions from locally mutable execution state.
- Verifiable release and reuse rules without RAM thresholds, timing gates,
  or precautionary lifetime infrastructure.

## Considered Options

- Model-bound descriptions with separate binding and execution scopes
- Context-bound role resolution without a shared graph description
- Process ownership with dedicated model and descriptor registration

## Decision Outcome

Chosen option: "Model-bound descriptions with separate binding and execution scopes", because
reusable meaning belongs to the qualified model description, whereas instance
values, host work, and requests have distinct shorter lifetimes.

The owners, permitted references, and transitions under More Information
form the proposed technical contract. They apply jointly to all graph types
and execution routes. Optional cost, time, and journey roles add only the
description parts they require.

A process lookup can implement this direction if it creates no independent
lifetime root. Its location alone does not determine ownership. This record
selects neither a global Dictionary nor Weak References, ConditionalWeakTable,
model annotations, service classes, or a particular initialization mechanism.

### Consequences

- Good, because shared role qualification and separate transient bindings
  prevent a second semantics and unnecessary repetition for every context
  or edge.
- Good, because instance, request, and transaction values do not become part
  of the model cache key or a global description.
- Good, because references and output values without active execution
  require no hidden DbContext lifetime.
- Bad, because model identity, provider qualification, the host lease, and
  request ownership must deliberately be verified separately.
- Bad, because a convenient factory or compiled expression must expose its
  reference chain; a read-only wrapper alone does not prove a suitable lifetime.
- Bad, because pooling and host context data require their own negative
  lifetime and separation tests.

### Confirmation

The current document check can verify metadata, sections, relative source
references, and table completeness. It is not a passing runtime demonstration
for the following acceptance matrix.

During implementation, cases OWN-001 through OWN-016 under More Information
will be demonstrated as individually identifiable positive, negative, or
boundary cases. Each test has exactly one Arrange, Act, Assert sequence.
Multiple assertions about the same result are permitted.

The evidence uses concrete model/context identities, controlled lifetime
events, reference chains, and explicit initialization/release events. Release
cases use controlled weak-reference/collectibility probes or equivalent
traceable ownership evidence. A single GC call, a waiting period, or an
unchanged process RAM value does not count as proof.

The trigger for implementation confirmation is the first production
implementation or a change to these ownership paths. When it occurs, the
relevant OWN cases must be executed, their EF/provider combination logged, and
the results and relevant reference chains recorded. Review agreement or compiler
success does not replace this. These verification steps establish neither a new
automatic performance gate nor a new testing framework.

## Pros and Cons of the Options

### Model-bound descriptions with separate binding and execution scopes

- Good, because fixed roles, converter assignments, and shared semantics
  are reused without sharing concrete host work.
- Good, because multiple instances use the same mapping and optional
  capabilities remain inactive during normal operation.
- Bad, because a published descriptor and every factory created from it
  must be checked for hidden back references.
- Bad, because the technical lifetime binding and atomic publication still
  require a qualified implementation.

### Context-bound role resolution without a shared graph description

- Good, because the ownership boundary lies close to the existing DbContext
  unit of work and context references need not escape through a second
  long-lived Graph cache.
- Good, because an independent context can release its own temporary
  qualification result.
- Bad, because the same model/definition combination must be resolved again
  in repeated contexts.
- Bad, because context pooling does not equate the logical usage boundary
  with CLR object lifetime, so context ownership alone does not solve the problem.

### Process ownership with dedicated model and descriptor registration

- Good, because a central owner can bring multiple sets of models and
  qualifications together under explicit management.
- Good, because an application that already provides a registry and release
  contract could deliberately organize reuse there.
- Bad, because Graph would have to maintain model lifetime, registration,
  invalidation, and release independently of the host.
- Bad, because with dynamic models, changing service providers, or unloadable
  components, this additional root can permanently retain more than the
  operation requires.
- Bad, because such an additional host contract is not part of the accepted
  normal use of Graph.

## More Information

#### 1. Ownership levels and permitted references

A scope describes an ownership and usage boundary. It does not require a
new runtime class, allocation, or transaction per table row.

| Level | Responsible owner and end | Values permitted to be retained | Not retained there |
| --- | --- | --- | --- |
| Immutable definition description | The qualified graph definition on the fully configured EF model; ends with its last authorized use. | Roles, type/component shapes, source and property assignments, declared domain rules, fixed configured structural constants. | Request instances, current host entities, readers, DbContext, or tenant values copied from its first use. |
| Qualified model-related descriptors | The concrete model/definition combination and required stable adapter profile; no independent process lifetime. | Associated EF metadata and stable converter/comparer assignments, required write/schema/index roles, and known model-related capabilities. | Effective request budgets, current database versions of edges/nodes, active transaction, connection, or retrieved data. |
| GraphAccess and graph binding | The DbContext in use and its current authorized use; the binding does not own it. | Descriptor reference, typed definition, its own complete instance value, and an explicit immutable query description. | Global registration of this concrete binding or storing its instance value back in model metadata. |
| Explicitly bound host scope | The qualified host unit of work and its actual end. | Required active view, transaction/session binding, and evidence of their usability. | Independent Graph commit or continued use after the promised host view ends. |
| Individual execution | The terminal call or open enumeration until completion and necessary cleanup. | Effective options, request parameters, filter parameter binding, search/batch/evidence state, readers, and working sets according to their protection lifetime. | Storing execution back in model/definition/process metadata. |
| Result without an active lease | The consumer under the declared result contract. | Its own typed reference values, position/projection data, and completed reports. | Hidden DbContext, reader, or borrowed buffer whose valid access has already ended. |

An owner may release its own resources. Model metadata, the host context,
connection, and transaction remain borrowed when the host owns them. Graph
does not release them on the host's behalf. A binding still retained by the
host can continue to reference its context; this does not promise that the
context is collectible after Dispose while the handle remains retained.
Graph does not, however, retain that binding through the model cache or a
global registry.

A DbContext must not be ended or returned to a pool before its executions
or streams still in use have ended. A reference to the context does not
automatically extend authorized host use.

#### 2. Identity of the reusable description

The reuse boundary comprises the fully qualified EF model actually used and
the graph definition assigned within it. A CLR DbContext type or a type name
alone is not a sufficient key. Two different models of the same context class
must not exchange role descriptions.

Graph instance keys, tenant, source, reference time, start/target nodes,
traversal conditions, page position, and call budget therefore do not become
EF model cache variants. An EF model actually configured differently by the
host remains a real model variant. Design-time and runtime models are not
equated merely because their type/table names match.

A required stable provider/adapter qualification is part of the qualification
binding. It may be combined separately with the same role description if its
prerequisites remain satisfied. The concrete key shape is not established as
a new public API. Distinct domain-relevant profiles must not collapse through
an incomplete lookup.

Stable declared information differs from current facts:

- Model/profile configuration can describe required SQL/mapping capabilities
  and roles. This does not imply an active server probe.
- Connection state, the current host transaction, schema/guard state, and
  data versions are qualified at the required execution point. An earlier
  observation is not a permanent model guarantee.
- Host defaults and host ceilings remain in their qualified option/host
  binding. The model retains no effective values calculated from an individual
  request. Call values cannot reconfigure host ceilings.

#### 3. Expressions, constants, and compiled functions

Published descriptions are immutable after qualification. Mutable configuration
builders, temporary collections, and intermediate factory state are not
published further. Multiple consumers read the same qualified roles; they
perform no reflection of their own per edge.

The following applies to Graph-owned expressions, delegates, and factories:

| Input form | Treatment in the reusable description |
| --- | --- |
| Pure role/component selector | The qualified form or a suitable prepared function may be retained for the model lifetime if its reference chain retains no shorter use. |
| Model-bound EF converter or comparer | The existing assignment and value semantics remain authoritative. Graph preparation respects their qualified ownership and usage contract; it invents no parallel converter. |
| Declared fixed instance, discriminator, or other genuine definition constant | May be retained if semantically stable for the definition and correctly owned. A FixedInstance value is not an accidentally captured request instance. |
| Mutable closure value or object-based key | Do not treat it as stable merely because of a readonly wrapper. If a snapshot is required, it must preserve the qualified value/comparer/component contract without loss. Copying host entity object graphs is not the default route. |
| Instance, filter, or other request parameter | Remains a parameter or value of the binding/execution; it is not converted into a long-lived constant description. |
| Context-related EF source filter | EF interpretation with the current context is preserved. Graph neither freezes the first tenant value nor replaces the filter with a self-compiled full-graph client check. |
| Delegate target with DbContext, host entity, reader, or scoped service | Must not be published as a Graph-owned shared model reference. Where the operation requires these data, they belong in its qualified shorter scope. |

An existing IModel may contain the expression forms EF provides for
context-related filters. The contract does not claim that EF models are
generally free of context references. Graph must not derive an additional
long-lived root, frozen parameter binding, or longer-lived Graph delegate
closure from them. Existing EF/provider translation remains effective on access.

An optional time input rule belongs to the temporal mapping declared for it.
Its reuse preserves the promised consistent interpretation without its own IO;
current input values are supplied at the request/mutation boundary. Graph
derives neither a new EF ValueConverter nor a call per edge from this.

Readonly views, Spans, and Memory values are not proof of memory ownership or
immutable contents. Borrowed views are not adopted into longer-lived
descriptions. Any required owned copy must be specifically justified and
checked against the value contract.

#### 4. Publication, concurrency, and scope transitions

Logical role qualification of the model/definition/profile combination is
provided jointly once. Concurrent first users receive no partially populated
descriptor. The concrete synchronization and avoidance of unnecessary parallel
preparation work are qualified in implementation; this does not require a
global lock or a class per role.

Shared descriptions contain no search lists, parameter containers, or work
counters modified per call. Different DbContexts may consume them jointly only
to the extent that their model/profile bindings match. This does not permit
overlapping operations on the same DbContext.

| Event | Permitted transition and subsequent ownership |
| --- | --- |
| Model configuration completes | Roles are qualified against this model; only a complete valid result may become jointly visible. |
| Model-specific qualification fails | No valid partial set is published. The concrete configuration error remains visible; a later different model variant is not poisoned by it. |
| A first request is canceled | Request ownership is cleaned up. A canceled request must not leave permanently incomplete shared initialization; this creates no automatic host retry. |
| A new graph instance is bound | The same suitable descriptor is combined with its own stable instance value and current context use; no new model qualification solely because of the instance value. |
| A request is constructed or derived | Its own parameters and options remain in its immutable description. No reader, search, or budget start merely through construction. |
| A terminal operation begins | The concrete request binds the current required host view and effective options. An explicitly previously bound host view must remain compatible and valid. |
| Enumeration pauses | The lease, reader/working data, and protection lifetime required for continuation remain according to the operation contract. An ended reader does not automatically end the required protection scope. |
| Execution ends or fails | Graph releases its own resources in the declared order. Original/cleanup errors and rollback state remain identifiable; the outer commit remains the host's responsibility. |
| The host ends the scope or returns the context to the pool | Old bindings must not begin new execution under the old authorization. A later lease of the same CLR context object is not the same logical use. |
| The last legitimate model/descriptor use ends | Graph-owned auxiliary registrations, handlers, or lookup roots do not independently retain the model/descriptor. Models retained by EF or the host itself may remain alive. |

A host binding receives validity evidence suitable for its qualified use.
DbContext.ContextId and its pool lease component are documented technical
attachment points; they are selected here neither as the sole implementation
nor as sole proof of disposed state, active transaction, database incarnation,
or domain authorization for the graph.

Without pooling, the actual host lifetime still applies. With pooling, the
old handle, return, and subsequent rental must remain distinguishable. Graph
does not retain a context to allow host errors in releasing it to continue
working unnoticed.

#### 5. Concrete acceptance cases

The following matrix describes planned evidence, rather than executed tests.
Its values are bounded test fixtures, rather than library defaults or
performance limits.

| ID | Arrangement and action | Expected result and independent observation |
| --- | --- | --- |
| OWN-001 | Two separate DbContexts use the same fully configured model and graph definition; each binds a different graph instance value. | Both bindings consume the same qualified description data and retain their different complete values. An instrumented qualification counter observes no second resolution solely because of context or instance; the physical form of internal wrappers remains open. |
| OWN-002 | The same context class uses two actually different models, one with endpoint property A and the other with B. | No descriptor exchange; both operations exclusively use their qualified mapping. Model identity and bound roles must be directly observable. |
| OWN-003 | Two graph definitions use the same host entities with different source/direction rules. | Separate qualified role descriptions; the definition is not guessed from the edge entity. |
| OWN-004 | A host filter reads the respective tenant value of the current context; tenant 11 and then tenant 22 use the same model. | The second execution sees only the permitted tenant-22 data. Provider parameters/result references prove that the first tenant value was not frozen. |
| OWN-005 | A model configuration declares FixedInstance(K); different calls use K or another value L. | K remains a legitimate definition constant; K uses the same description. L is rejected according to the reference/configuration contract and creates no new model variant. |
| OWN-006 | A Graph-owned prepared delegate or factory attempts to retain a concrete DbContext or scoped service. | The ownership path concerned is not published as a shared model reference; the qualified short-lived parameter/binding route or a recognized configuration/support error is required. No silent context root. |
| OWN-007 | After all context-related owners end, only the host model owner remains. | Graph-owned descriptor references keep no additional concrete contexts/host entities alive. Controlled reference chains distinguish native host/EF roots from Graph roots; no RAM threshold. |
| OWN-008 | All legitimate model owners and bindings are released while the Graph adapter remains alive. | A Graph-owned registry does not prevent model release. The probe follows the concrete model/descriptor chain under controlled reachability; it requires no particular GC timing. |
| OWN-009 | A pooled context is rented with tenant 11, bound, returned, and rented again with tenant 22. The old handle is then used. | The old handle starts no valid new operation in lease 22. A new handle uses the current tenant value. The host lease and effective parameters must be checked separately. |
| OWN-010 | The host ends a context; an old Graph handle then attempts a terminal operation. | No successful Graph access under the old use, no new implicit context/connection creation; errors and any necessary cleanup remain visible. |
| OWN-011 | A stream is started, requested once, paused, and then explicitly ended. | The required owned lease/reader/working resources remain alive during the pause and are released after their actual scope ends. Controlled event signals verify order without sleep or timing assumptions. |
| OWN-012 | Two permitted executions on different compatible contexts consume the same description with different filters and budgets. | The description remains unchanged; no shared work lists, parameters, or counters. View/budget references remain operation-specific. |
| OWN-013 | A nontrivial key converter, comparer, or composite key is used across queries, mutations, and maintenance. | All consumers retain the same native equality/component meaning; no string/long substitute and no new snapshot semantics. |
| OWN-014 | Initialization of a first request fails or is canceled; another legitimate call then uses the model. | No half-finished shared state and no initialization permanently poisoned by request cancellation. An actual deterministic model error, however, remains a model error. |
| OWN-015 | A definition-wide stable value and a mutable closure value have the same current contents; only the closure then changes. | The genuine constant remains stable; request binding or a qualified snapshot follows the declared contract. The same initial value does not justify a shared long-lived closure. |
| OWN-016 | Pure reference/position output completes and is retained after host use ends. | Owned values remain usable under the result contract without requiring a hidden DbContext, reader, or expired pool buffer. |

OWN-007 and OWN-008 check reachability additionally created by Graph. They
claim neither a particular memory structure of the EF host nor that a model
intentionally retained by the host must be collectible. A context-related
filter within a host model is therefore not categorically classified as a
Graph memory leak.

### Re-evaluation Triggers

- A new EF/provider line changes the model/service or context-pooling lifetime
  on which a qualified ownership path relies.
- A new mapping requires a different model variant for domain reasons or a
  new definition parameter beyond the existing contract.
- A reference-chain analysis or an OWN case shows an additional Graph root,
  frozen context values, or an invalid scope transition.
- A concretely measured initialization/memory requirement justifies different
  technical storage under the same ownership guarantees. This commissions
  neither global cache infrastructure nor automatic performance thresholds.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: Technical working draft recorded for the separate ownership and lifetime boundaries; accepted Graph contracts remain unchanged.
- 2026-10-28: EF primary sources on model caching, context filters, pooling, and ContextId/Lease read; implementation and release evidence remain outstanding.

- 2026-10-29: Record incorporated into the standalone repository corpus; sources and contract/case identifiers preserved. Incorporation grants no new acceptance or implementation confirmation.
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
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Immutable model descriptor](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelDescriptor.cs) and [actual-model compiler](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelCompiler.cs) own reusable mapping meaning.
- [Context rental](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphContextRental.cs), [binding](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphBinding.cs) and [execution binding](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphExecutionBinding.cs) keep model, rental, instance and request lifetimes distinct.
- [Binding acceptance cases](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Access/GraphBindingAcceptanceTests.cs) exercise the existing public access and invalid lifetime boundaries. Their results are the TRX results of the CI and release runs.
- The OWN matrix above remains the behavior/confirmation inventory; source-design acceptance does not claim every case independently executed on every provider.

### Sources

- [Microsoft: alternating between models with the same DbContext type](https://learn.microsoft.com/en-us/ef/core/modeling/dynamic-model) (primary source; retrieved 2026-10-28)
- [Microsoft: global query filters and current context data](https://learn.microsoft.com/en-us/ef/core/querying/filters) (primary source; retrieved 2026-10-28)
- [Microsoft: context pooling and compiled query/model boundaries](https://learn.microsoft.com/en-us/ef/core/performance/advanced-performance-topics) (primary source; retrieved 2026-10-28)
- [Microsoft: DbContext lifetime and thread safety](https://learn.microsoft.com/en-us/ef/core/dbcontext-configuration/) (primary source; retrieved 2026-10-28)
- [Microsoft: DbContext.ContextId](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.dbcontext.contextid?view=efcore-10.0) (primary source; retrieved 2026-10-28)
- [Microsoft: DbContextId.Lease](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.dbcontextid.lease?view=efcore-10.0) (primary source; retrieved 2026-10-28)
