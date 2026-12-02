---
id: D-027
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Graph identity constraints, native access paths and ownership-safe EF schema reconciliation"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-027 -- Reconcile graph schema by obligation and actual ownership

## Context and Problem Statement

Graph mappings need native identity protection and efficient scoped access.
An EF index can serve a lookup without being a principal `IKey`; a unique
index can prove one tuple without proving a different subset. Existing host
schema should be reused when it actually satisfies the requirement and
preserved when the host has adopted or changed it.

The native provider can add prefix lengths and other physical facets during
finalization. Earlier CLR-only assumptions cannot certify the final native
key or index. [D-026](D-026-typed-ef-roles-and-model-qualification.md) defines
the typed role inputs; this decision defines their schema-planning boundary.

## Decision Drivers

- Distinguish uniqueness, principal/FK integrity and lookup requirements.
- Retain complete instance scope for endpoints and feature owners.
- Reuse suitable host objects while preserving explicit host decisions.
- Qualify native column, converter, collation and index facts.
- Capture facts only after native key/index budgeting.
- Expose unresolved physical-integrity obligations to later execution.
- Avoid access-time DDL, hidden commits and unrelated blanket indexes.

## Considered Options

- Obligation-specific planning with ownership-safe reconciliation
- Create a separate Graph index for every declared role
- Require all graph schema objects to be configured manually

## Decision Outcome

Chosen option: "Obligation-specific planning with ownership-safe reconciliation", because
it can reuse proven host schema without confusing physical access coverage
with relational identity or removing host-owned metadata.

`GraphIndexPlanner` derives identity, principal-key/FK, forward/reverse
lookup, ordering and active feature-owner requirements from bound roles.
The reconcilers compare each requirement with qualified existing metadata,
add applicable convention objects and retain ownership snapshots. They
remove obsolete objects only when Graph created them and their configuration
source, shape and native annotations remain unchanged.

The MySQL/MariaDB policy participates in the existing Doka provider pipeline.
Schema reconciliation runs before Doka's index-length convention; a separate
capture convention runs after native budgeting and before runtime metadata
stripping. A later model change invalidating qualification must fail visibly
instead of publishing stale facts.

### Consequences

- Good, because applicable graph schema enters normal EF migration metadata
  without requiring a schema mutation when access is first obtained.
- Good, because suitable host keys and access paths can be reused and remain
  under the host's ownership.
- Good, because unresolved native integrity has an explicit descriptor
  obligation rather than a misleading success flag.
- Bad, because matching includes configuration provenance and physical facts,
  rather than just a property-name sequence.
- Bad, because native multi-source identity, undirected uniqueness and
  join-backed endpoint integrity still require execution/schema qualification
  before successful native operations can be claimed.

### Confirmation

The focused confirmation command is
`dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Tests --configuration Release -- --filter-class "*GraphIndexAcceptanceTests"`.
Inspect the actual model and native Doka offline DDL, with no connection
opening. Expect complete scope, correct principal `IKey`/FK tuples,
forward/reverse leading access tuples, deterministic order suffixes and only the
owner/range paths for enabled features. Repeating equivalent mapping must not
duplicate schema objects.

Adversarial cases must reject uniqueness inference from an extra-column
unique tuple, avoid using a filtered or prefixed host index as unconditional
identity protection, and preserve unknown collation/native-option uncertainty.
A global NodeId primary key does not eliminate the required scoped endpoint
FK. A filtered participation source must not cause unconditional constraints
on unrelated host rows. Rename, adopt or change a Graph-created index and
verify that reconciliation preserves it. A later custom convention must
either precede capture or trigger the explicit drift failure.

On 2026-10-29 the complete 129-case EF suite passed after a full Release
build with zero warnings/errors. Actual model/offline-DDL controls cover
scope/principal tuples, existing host paths, ownership/adoption, late drift,
fixed and mapped owner kinds and active feature paths. The payload FullText
control passes both with and without write-only data selection: only
required access tuples affect qualification. Unknown engine/table facts
and genuinely missing required paths remain explicit obligations.
Temporary ownership is released on successful handoff and on the tested
read-only guard/verification failures while the source model remains alive.
No native database
constraint enforcement, migration application or write-integrity result is
established by this record. The later native provider qualification must
exercise multi-source, undirected and join-owner integrity on the actual
database and driver.

That native enforcement and migration-application evidence remains pending.

## Pros and Cons of the Options

### Obligation-specific planning with ownership-safe reconciliation

- Good, because principal relationships, uniqueness and B-tree access have
  different proof predicates and can be tested independently.
- Good, because immutable requirements and bounded native policy keep Graph
  semantics separate from provider-specific physical facts.
- Bad, because reuse and removal need exact ownership and facet comparisons.

### Create a separate Graph index for every declared role

- Good, because generated object provenance and a fixed creation rule are
  straightforward to explain.
- Bad, because duplicated host access paths add storage and write work.
- Bad, because creating more indexes still does not prove principal-key,
  filtered-participation or undirected identity obligations.

### Require all graph schema objects to be configured manually

- Good, because the host retains explicit control over every schema object.
- Bad, because users must reconstruct the same role-dependent requirements
  and can omit complete scopes or active owner paths.
- Bad, because the accepted automatic applicable-schema behavior would be
  lost without improving its qualification.

## More Information

Identity uniqueness concerns the entire required tuple. `Unique(A,B,C)`
does not prove uniqueness of `(A,B)`. Conversely, a fully qualified unique
subset can establish a wider tuple's uniqueness where null, filter and
native equality semantics permit that implication. Neither case makes a
plain unique index an EF principal `IKey`.

Lookup coverage is a separate question. A native B-tree with a suitable
leading tuple can support a required access path when order, direction,
prefix lengths, filters, null handling, collation and provider options are
qualified. A unique constraint does not by itself prove optimal adjacency
access. Forward and reverse traversal and deterministic ordering therefore
have their own requirements.

Instance scope remains part of scoped relationship protection even when
NodeId is globally unique. True endpoints and window, recurrence and duration
owners retain the complete graph/owner identity. Source filters describe
participation; they do not authorize unconditional foreign keys or unique
constraints on host rows that are outside that participation. A host-data
projection has the separate boundary described in D-026.

An existing navigation with a storage FK different from canonical Graph
identity retains dependent FK, actual principal key and canonical node key
separately. A scoped storage-principal FK protects the relationship actually
stored. Canonical public uniqueness and the principal lookup protect its
Graph interpretation. Planning must never pair a long storage column with a
Guid public principal column or rewrite the host key to make it fit.
Join-dependent simple identity and complete owner membership remain explicit
native integrity obligations where ordinary row constraints cannot prove
them.

Simple owner integrity also includes the edge kind. Fixed directed and
undirected definitions can constrain an independently mapped owner-kind
column through its actual converter and native SQL literal. Mixed owners
retain the mapped discriminator interpretation. Such checks require a
whole-table participation proof across all definitions sharing the table;
`GraphOwnedRows` by itself is insufficient. Filtered or shared populations
retain explicit conditional integrity obligations instead of an unsafe check.
Undirected and mixed owners also retain orientation-aware resolution: an
ordered owner FK must not reject a valid reversed undirected reference.

Graph-created FKs retain their declared dependent and principal components.
Leaving their component source unset lets EF rediscover a different
relationship and create shadow FK columns. A new Graph alternate key that
contains shadow properties needs DataAnnotation key priority: EF rejects a
referenced shadow alternate key whose source remains Convention, even when
the relationship targets the correct tuple. The Restrict delete facet of
a new Graph FK also needs DataAnnotation priority to survive later
requiredness conventions. Existing host objects are not promoted; explicit
host Fluent configuration remains stronger. Ownership records the actual
created sources and facets. Verification inspects the final tuple and delete
behavior rather than inferring them from an exception's displayed primary key.

EF's conceptual FK compatibility compares CLR component types, including
enum types, independently of provider converters. A byte and a byte-backed
enum can share a native representation while failing that conceptual check.
Graph then preserves the mapped columns and a NativeRelationshipIntegrity
obligation instead of creating an invalid EF FK or extra bridge columns.
Actual native enforcement remains part of provider execution qualification.

Graph ownership is attached to object references in the mutable model and
snapshots the properties, uniqueness/direction, configuration sources and
annotations. Reconciliation may share an object across definitions. It must
not delete a still-required object or one the host renamed, reconfigured or
adopted. A matching name is not evidence of ownership. Hashes used for schema
object names do not become Graph address or identity values.

Native facts include real table/column mappings, converted provider types,
length, precision, scale, character set, collation and index/key options.
Unknown or unsupported facts do not silently become CLR ordinal equality
or unrestricted B-tree coverage. EF 10 mapped scalar components are used;
the design does not assume an EF 11 nested complex-property index API.

Private proof schema is explicitly addressed by definition and native graph
or owner components. Its model validates version/incarnation coverage and
component conflicts. Creating its table metadata does not initialize proof
rows, prove delete/recreate safety or implement ABA protection. Those require
actual transactional native proof handling.

Fixed private addresses are real mapped properties. Their construction
receives the host's ordinary property conventions, including ValueObject
converters; native qualification reads that actual property afterward.
A type-only mapping lookup is insufficient to apply property conventions.
Native Guid mappings such as `binary(16)` may carry their finite width in
the store type while leaving `Size` unset. Index qualification must preserve
that native fact instead of treating the key as unbounded.

Multi-source logical identity and maintained adjacency, undirected unordered
edge identity, and join-backed participation/owner integrity need their
complete native schema and write plans. `Unique(A,B)` alone does not prevent
both `(A,B)` and `(B,A)`. These obligations remain required in the native
execution phase; this decision does not reduce them to model annotations.
Cost and time properties receive no blanket indexes unrelated to active
operations.

### Re-evaluation Triggers

- Native budgeting changes a tuple or equality facet after Graph capture.
- A supported host index option cannot be classified for safe reuse.
- A host adoption or late-convention case causes unintended removal or drift.
- A native integrity plan cannot enforce a retained multi-source, undirected
  or join-backed obligation.
- A new active operation needs an access path not represented by its roles.

### Current multigraph adjacency lookup tuple

Endpoint-leading adjacency indexes append the complete logical original
identity before kind/opposite-endpoint components when the existing provider
`CanCreateOptionalIndex` width policy admits that full tuple. If it does not,
`GraphIndexPlanner` retains the exact narrower reference tuple. Wide keys are
not truncated, implicitly prefixed or newly rejected for this optional lookup.
Ordinary migration metadata owns the index; runtime access does not create it.

[Lookup index controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Adjacency/GraphAdjacencyLookupIndexTests.cs)
cover full tuple selection and policy fallback. The
[native named-arc reader](../../src/Doka.EntityFrameworkCore.Graph.MySql/Adjacency/MySqlGraphAdjacencyRead.cs)
separately checks actual ordered unique full-width visible BTREE primary-key
facts before using `FORCE INDEX (PRIMARY)` for logical original lookup. It
retains owner/decoder predicates and mutation-root locking. A nonmatching
catalog tuple keeps the qualified unhinted route. Model intent alone never
qualifies that native hint; no new SHOW privilege or runtime index DDL is added.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Distinguished identity, principal/FK and physical access proofs,
  including host ownership and pending native execution obligations.
- 2026-10-29: Verified offline model/DDL and adversarial ownership/access-path
  controls in the complete 129-case EF run.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Recorded complete logical endpoint lookup budgeting, unchanged narrow fallback and separately catalog-qualified native PRIMARY access.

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
- 2026-11-29: Wrote the reproduction commands for the Microsoft Testing Platform;
  the decision is unchanged.

### Implementation References

- [Requirements](../../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexRequirement.cs)
  and [planner](../../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexPlanner.cs).
- [Index reconciler](../../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexReconciler.cs),
  [constraint reconciler](../../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphConstraintReconciler.cs)
  and [ownership snapshots](../../src/Doka.EntityFrameworkCore.Graph/Indexes/GraphIndexOwnership.cs).
- [Provider policy seam](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/IGraphProviderModelPolicy.cs),
  [Doka MySQL/MariaDB policy](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mapping/MySqlGraphModelPolicy.cs)
  and [native identity facts](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mapping/MySqlGraphIdentityFacts.cs).
- [Convention placement](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/GraphConventionSetPlugin.cs)
  and [schema/capture finalizers](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/GraphModelFinalizingConvention.cs).
- [Index acceptance controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Indexes/GraphIndexAcceptanceTests.cs)
  passed for the offline model/DDL profile; native integrity remains pending.

### Sources

- [EF Core 10 FK property discovery](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/Conventions/ForeignKeyPropertyDiscoveryConvention.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10 referenced shadow-key validation](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Infrastructure/ModelValidator.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10 delete convention priority](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/Conventions/CascadeDeleteConvention.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10 conceptual FK type compatibility](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/Internal/ForeignKey.cs) (primary source; retrieved 2026-10-29)
- [EF Core index behavior](https://learn.microsoft.com/en-us/ef/core/modeling/indexes) (primary source; retrieved 2026-10-29)
- [Microsoft foreign and principal keys](https://learn.microsoft.com/en-us/ef/core/modeling/relationships/foreign-and-principal-keys) (primary source; retrieved 2026-10-29)
- [EF Core 10 runtime relational annotation handling](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Metadata/Conventions/RelationalRuntimeModelConvention.cs) (primary source; retrieved 2026-10-29)
- [Doka 10.6.2 native convention ordering](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/6e2618140d821bd6befdf46181fcb82dca323c4f/src/Doka.EntityFrameworkCore.MySql/Internal/Metadata/Conventions/MySqlConventionSetBuilder.cs) (primary source; retrieved 2026-10-29)
- [Doka 10.6.2 physical key/index budgeting](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/6e2618140d821bd6befdf46181fcb82dca323c4f/src/Doka.EntityFrameworkCore.MySql/Internal/Metadata/Conventions/MySqlIndexLengthConvention.cs) (primary source; retrieved 2026-10-29)
