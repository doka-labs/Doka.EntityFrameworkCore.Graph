---
id: D-026
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Typed EF graph roles, canonical keys and qualification before context binding"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-026 -- Qualify typed graph roles against the actual EF model

## Context and Problem Statement

Graph definitions describe roles on existing host models. The same host
entity can participate in several definitions without inheritance from a
Graph entity base class. Instance, node and edge identity must retain their
canonical CLR types and the host's mapped component, converter and native
equality contracts.

Typed declarations catch incompatible expressions at compilation, but they
cannot prove that a selected property exists in the finalized EF model or
that a navigation has the required principal and complete scope. A successful
C# compilation therefore needs a second, model-specific qualification step.
The accepted ownership and lifetime boundaries remain in
[D-001](D-001-mapping-metadata-ownership-and-lifetimes.md); this record proposes
the concrete declaration and binding design without changing that contract.

## Decision Drivers

- Retain typed graph access, complete canonical keys and explicit roles.
- Reuse existing mapped properties, fields, shadows and value converters.
- Distinguish graph participation, host population and host-data projection.
- Keep numeric, presence, time and duration semantics in the shared core.
- Reject invalid models before an operation can perform data IO.
- Qualify once per actual model without retaining context or tenant state.
- Preserve host context, transaction and pool-rental ownership.

## Considered Options

- Typed declarations followed by actual-model qualification
- Runtime role dictionaries resolved on every operation
- Dedicated Graph entity hierarchy with inferred roles

## Decision Outcome

Chosen option: "Typed declarations followed by actual-model qualification", because
compile-time expression types and finalized EF metadata address different
failure classes while preserving existing host entities.

The declaration builders retain explicit property, component and navigation
selections. Finalization binds them to actual metadata, validates the whole
definition, reconciles applicable schema requirements and captures immutable
descriptors. Access consumes that descriptor through
`GraphModelMapping.Get(actualModel, accessType)`.

`context.Graph<TAccess>()` constructs a new typed access object and binds it
once to the current host context rental. `InGraph(key)` is a separate step
that supplies the complete instance key. The two-key access form uses the
core `SimpleEdgeKey<TNodeKey>`; independent edge identity belongs to the
explicit multigraph form. Binding and reference construction perform no
data IO, schema creation or hidden `SaveChanges`.

### Consequences

- Good, because incompatible role value types remain compiler errors, while
  missing metadata and canonical-model mismatches have explicit mapping errors.
- Good, because ordinary host entity design and native converters remain
  authoritative instead of being copied into a Graph-owned entity hierarchy.
- Good, because finalized descriptors avoid reflection and requalification
  for each traversed edge.
- Bad, because every supported declaration needs a real validator, immutable
  descriptor and downstream consumer; a fluent method alone is insufficient.
- Bad, because compatible CLR types do not prove translatable queries, native
  integrity or safe writes; those execution obligations remain separate.

### Confirmation

Confirmation uses the actual product assemblies:
`dotnet test tests/Doka.EntityFrameworkCore.Graph.Tests/Doka.EntityFrameworkCore.Graph.Tests.csproj --configuration Release`.
Expect successful family, SCIM, route, mixed, shadow and fixed-instance
models, plus explicit component owners, converted single keys and fields.
Compile each GC-D01 through GC-D15 negative independently against its
successful positive control and check its intended diagnostic. A generic
compiler failure is not sufficient evidence. Compile-successful canonical
key mismatch, private-proof conflict and incomplete private-proof models
must throw the distinguished mapping failure before data IO.

Adversarial binding checks must distinguish two actual models with the same
context/access CLR types, per-context options and tenant settings. Dispose
or return a pooled context, rent it again and verify that an old access or
scope remains invalid. A matching CLR context object alone cannot revive
the previous rental.

On 2026-10-29 the complete EF suite passed 129 cases, zero failed or skipped,
after a full five-project Release build with zero warnings/errors. The
family, SCIM, route, mixed, shadow and fixed models bind actual product
assemblies. Each of the 15 mapping compiler negatives has its own successful
positive compile/bind baseline and exact diagnostic assertion. The three
compile-success model failures above reject with their exact runtime codes.
Current-model, context-option, tenant and pooled-rental isolation controls
also passed. This establishes the tested model and binding profile; native
SQL execution and data-dependent role consumers remain pending as separate
qualification obligations.

## Pros and Cons of the Options

### Typed declarations followed by actual-model qualification

- Good, because typed inputs preserve the public key and feature contracts
  while actual metadata supplies property, principal and native facts.
- Good, because one model-owned descriptor can serve all contexts using that
  exact model without owning their operation state.
- Bad, because qualification must cover the complete definition and detect
  later convention drift before publication.

### Runtime role dictionaries resolved on every operation

- Good, because a dictionary can describe dynamically assembled roles with
  little declaration-specific API surface.
- Bad, because string/object entries lose the accepted compiler checks and
  defer mistakes until execution.
- Bad, because repeated metadata resolution adds operation-path work and
  makes partial validation easier to mistake for a qualified model.

### Dedicated Graph entity hierarchy with inferred roles

- Good, because fixed base members can make one conventional storage layout
  straightforward to discover.
- Bad, because host entities, shadow properties and composite identities
  would need adaptation to a new inheritance and storage contract.
- Bad, because inferred defaults cannot preserve the accepted explicit
  graph kind, ownership and participation distinctions.

## More Information

### Constructor member binding

Ordinary canonical key classes follow normal C# naming: a constructor parameter
such as `tenantId` can bind the readable `TenantId` member. Binding requires one
type-compatible member under ordinal case-insensitive name comparison; `Id` and
`ID` together are ambiguous and rejected. The selected member retains its actual
name. Tuple positions retain exact ordinal runtime member names. This rule binds
CLR constructor members only; it does not change native key equality, database
collation or component ordering. Validation does not execute constructors/getters
or prove arbitrary constructor behavior inverse to the supplied projection.

The model qualification surface has seventeen explicit responsibilities.
These are model obligations; a captured flag does not prove data-dependent
runtime validity.

| Responsibility | Required model consumer |
| --- | --- |
| 1. Definition identity, directed/undirected kind, simple/multigraph and self-edge choice | Shared rules, definition validation and descriptor/schema planning; graph kind never defaults. |
| 2. Fixed or mapped instance and explicit ownership | Canonical instance validation, binding and proof identity. |
| 3. Source and participation filters | Qualified expressions and source descriptors; ordinary host query filters remain late-bound. |
| 4. Instance key and ordered component shape | Canonical type, explicit composition/decomposition and complete scoped native tuple. |
| 5. Node identity | Canonical references, scoped identity and principal/FK planning. |
| 6. Edge identity | Structural simple-edge or named multigraph identity and appropriate uniqueness. |
| 7. Endpoints and navigation foreign keys | Actual dependent, principal and canonical-node tuples with complete scope. |
| 8. Participation, host population and entity projection | Distinct source/projection descriptors and explicit projection qualification. |
| 9. Default order and unique extension | Qualified ordered components, deterministic suffix and active lookup requirement. |
| 10. Creation data, presence, constants, defaults and generation | Protected structural roles and a complete creation-value plan. |
| 11. Host version and incarnation | Proof component types, ownership and coverage. |
| 12. Private proof components and tables | Conflict/completeness validation and explicit schema identity; no automatic initialization. |
| 13. Nonnegative and signed costs | Typed long/decimal handles, names and distinct read, constant and write roles. |
| 14. Time converter and precision | Shared GraphTimePolicy and explicit generated-model reconstructibility. |
| 15. Single presence and multiple windows | Form, owner, properties and only the applicable owner/range access paths. |
| 16. Structured recurrence, exceptions and clear | Core recurrence types, owner/clear-write roles and source planning. |
| 17. Constant, edge and profile duration; FIFO, transfer and availability choices | Qualified feature roles and core validation of known constants; runtime coverage and FIFO remain pending consumers. |

Name overloads refer to already mapped properties at finalization and never
create a new shadow property for a misspelling. Direct expressions can refer
to mapped properties or fields; explicit `EF.Property<T>` supports shadows
and must use the actual mapped CLR type. Component identities remain ordered
native columns, rather than serialized strings or identity hashes.
Native readers must project needed shadow role values before a no-tracking
host-entity output loses their tracker-owned storage.

The Core `GraphValue<T>` is the sole presence contract for mapping and mutation
inputs; the pre-release EF forwarding wrapper was removed. Unspecified,
present-null and present-value retain that distinction. EF declarations
reuse core cost, time, recurrence and duration authorities; they do not
implement competing semantic rules. Repeated configuration has explicit
equivalence/overlay or conflict behavior instead of silent last-writer wins.

`Nodes<TEntity>` describes a participation source. `HostNodes<TEntity>`
describes host-owned node existence and therefore retains its coordinated
lifecycle obligations. `HasEntity(...)` selects host data for projection;
it does not turn a global host row into graph-scoped participation. For
example, a globally keyed user row can supply data to memberships in several
graphs. The projection is allowed even when that target is also declared as
a Graph source elsewhere. Graph does not inject a graph-key column, scope
predicate or participation filter into that host-data relationship. True
endpoints and window, recurrence or duration owners still require their full
graph scope and the appropriate participation/integrity proof.

An existing navigation can point through physical `StorageId: long` while
the node's public Graph identity is `PublicId: Guid`. Qualification retains
three facts: the dependent FK tuple, its actual principal-key tuple and the
canonical node-key tuple. A direct binding can project canonical components
from the dependent row when the tuples correspond. A `PrincipalJoin` binding
requires the qualified principal lookup to obtain the public key. It neither
casts long to Guid nor rewrites the host primary key or navigation FK.
Native execution must later realize that join in its qualified bulk query
or write plan, without tracker navigation loading or a query per edge.
That native read/write qualification remains pending.

The descriptor cache is weakly keyed by actual `IModel`. It retains no
`DbContext`, connection, transaction, tenant value, mutable declaration or
builder. Per-rental binding owns the borrowed context and complete
`DbContextId`, including the pool lease. A finalized model is a metadata
authority, not a proof that arbitrary host data satisfies all graph rules.

Owner-key bindings retain canonical member paths from the declared key
decomposition. They distinguish `First`, `Second` and the root `Kind` of a
`SimpleEdgeKey<TNodeKey>` even when node keys are composite or mapped columns
are renamed or reordered. A node's own `Kind` member is not the edge's kind.
Flattened native property positions cannot supply that distinction alone.

The canonical simple identity includes kind for every graph. A fixed
directed or undirected definition supplies it as a constant when its parent
edge has no kind column. A mixed definition retains the explicitly mapped
discriminator and directed/undirected values. A declared owner-kind column
remains present and protected; it is not dropped to fit a shorter physical
parent tuple. Whole-value key mappings that do not expose independent
components retain an explicit integrity qualification requirement.

### Re-evaluation Triggers

- A newly supported role has no validator, descriptor or actual consumer.
- An EF lifecycle change affects property resolution or final publication.
- A native endpoint plan cannot preserve all three qualified identity tuples.
- A host-data projection requires an explicit new graph participation contract.
- A pool or cache probe reveals context, tenant or lease state crossing owners.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recorded the concrete typed declaration and actual-model binding
  proposal under the existing role, ownership and canonical-key contracts.
- 2026-10-29: Verified the model/binding/compiler profile in the complete
  129-case EF run; retained native execution as a separate qualification.
- 2026-11-03: Removed the forwarding input wrapper in favor of the existing Core GraphValue contract; source-property selection now shares one rule across bound/final metadata. Mutable and immutable model lifetimes remain distinct. Confirmation is recorded separately from proposed approval status.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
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

- [Typed model builder](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelBuilder.cs),
  [selections](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphSelection.cs)
  and [declarations](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphDefinitionDeclaration.cs).
- [Compiler](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelCompiler.cs),
  [validator](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelValidator.cs)
  and [endpoint descriptor](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphKeyDescriptor.cs).
- [Typed access](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphAccess.cs)
  and [context-rental binding](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphBinding.cs).
- [Role acceptance](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mapping/GraphRoleAcceptanceTests.cs),
  [invalid models](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mapping/GraphInvalidModelTests.cs),
  [compiler cases](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Compiler/GraphMappingCompilationTests.cs)
  and [binding acceptance](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Access/GraphBindingAcceptanceTests.cs)
  passed in the complete 129-case EF run described above.
- [D-027](D-027-model-index-ownership-and-schema-reconciliation.md) covers
  schema reconciliation; [D-028](D-028-runtime-and-generated-graph-model-metadata.md)
  covers ordinary and generated metadata lifetimes.

### Sources

- [Microsoft entity property mapping](https://learn.microsoft.com/en-us/ef/core/modeling/entity-properties) (primary source; retrieved 2026-10-29)
- [Microsoft foreign and principal keys](https://learn.microsoft.com/en-us/ef/core/modeling/relationships/foreign-and-principal-keys) (primary source; retrieved 2026-10-29)
- [Microsoft shadow properties](https://learn.microsoft.com/en-us/ef/core/modeling/shadow-properties) (primary source; retrieved 2026-10-29)
- [Microsoft backing fields](https://learn.microsoft.com/en-us/ef/core/modeling/backing-field) (primary source; retrieved 2026-10-29)
- [EF Core 10 convention service contract](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.metadata.conventions.infrastructure.iconventionsetplugin?view=efcore-10.0) (primary source; retrieved 2026-10-29)
