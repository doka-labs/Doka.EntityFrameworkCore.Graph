---
id: D-050
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Native public set results, relational composition and owned pagination positions"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-050 -- Compose public graph sets through native result relations

## Context and Problem Statement

Pair reachability and private solver helpers do not supply the public population,
neighbor, reached-node and origin/destination result families. SCIM needs a
deduplicated groups view with direct-membership precedence, native Host joins,
filtering, ordering and pages. Implementing these operations as a consumer-side
loop over pair queries repeats work and breaks a shared coherent read lifetime.

## Decision Drivers

- One authority for native identity, participation, orientation and admission.
- SQL filtering, comparison, ordering, counts and projections without local fallbacks.
- Genuine populations without fabricated required anchors.
- Bounded native traversal state and explicit temporary or installed storage.
- Typed references by default and explicitly requested no-tracking Host entities.
- Independent exact and exploratory completion contracts.

## Considered Options

- Materialize graph entities and compose the result locally
- Expose immutable public queries backed by owned native result relations
- Execute an existing pair query separately for every candidate

## Decision Outcome

Chosen option: "Expose immutable public queries backed by owned native result relations",
because the existing mapped source and read owners can provide one relational
composition boundary without a second graph or comparison engine.

Public descriptions retain their mapping, complete graph address, view, admission
predicates and Host policy. Opening a terminal creates the real result relation.
Multi-origin expansion retains origin identity throughout its native frontier and
visited relations; it does not loop over pairs. Direct connections use actual
original endpoints and preserve direct precedence when another path also exists.
Oriented edge output reuses the compact Core `GraphStep` value and retains original
edge identity. Population output remains distinct from traversal admission.
Mapped graph coordinates remain native SQL fields in reference predicates. A true
fixed instance instead has an immutable configuration key and uses the existing
CLR configuration-literal comparison; private proof addresses do not redefine it.

Graph-to-graph existence shares one actual read owner. Host queries must originate
from the bound context and retain qualified native source and identity metadata.
Unsupported translation fails rather than invoking an in-memory predicate. Host
entity projection is explicit and does not add tracking or synchronize tracked data.

Unpaged output does not require a gratuitous presentation sort. Pages apply the
declared default order or requested order, completed by native uniqueness fields.
Positions contain owned scalar values and bind definition, store, instance, view,
semantic description and effective order. They do not require a surviving anchor
row. Import validates the closed format and metadata before database IO; execution
requalifies the native mapping. Counts are exact and explicitly requested before
the page boundary. Offset uses its actual nonnegative `long` value.

The MySql adapter delegates the actual configured Doka/Host query postprocessor
before its narrow paging and Graph-projection adjustments. Runtime offset values
remain parameters. The selected Graph binary projection uses existing raw native
byte transport; it does not replace ordinary Host binary mappings globally.
Captured dependencies remain caller-stable under D-034; no automatic snapshot of
arbitrary getters is introduced.
Mutable key objects must likewise stay stable during one operation; independently
completed calls read their current registered canonical components for position binding.

The adapter activates the actual registered native compilation factory with a
cloned EF dependency record that changes only its postprocessor factory. Core
replacement options and the registered postprocessor service remain untouched.
Opaque custom compilation factories retain ordinary Host execution; Graph set
execution rejects an unqualified pipeline before IO. The forwarding experimental
precompiled-query entry retains the SDK's existing experimental designation.

Native result SQL uses stable execution-local producer slots. Distinct simultaneous
relations have separate slots; repeated equivalent executions reuse the same SQL
shape. Operation IDs and graph values remain parameters. Random SQL identifiers or
parameter names would force distinct EF compiled-query cache keys on every call.
Qualified source scans reuse the existing native keyset continuation over origin
sequence and the complete physical locator. Unsupported locator shapes retain the
reference route with an actual 64-bit offset.

Raw integral source fields retain their declared 64-bit wire envelope. MariaDB can
choose a 32-bit result header for a simple SIGNED cast of a narrow operand. The
producer therefore uses an exact DECIMAL(20,0) intermediate before the signed or
unsigned cast. This preserves every 64-bit integer, including noncanonical Boolean
data, while leaving the strict native-reader type check intact. Logical typed key
decoding separately uses checked conversion to its declared provider scalar and
then invokes the configured canonical converter once.

### Consequences

- Good, because public consumers can compose actual graph sets with native Host data.
- Good, because ordinary callers request neither Host entities nor exact totals implicitly.
- Good, because result facts and original-edge orientation share existing value types.
- Bad, because result production can require several native statements and a compatible Host read view.
- Bad, because installed storage adds explicit schema and operation-row cleanup obligations.
- Bad, because query-expression and provider-pipeline compatibility require concrete qualification.

### Confirmation

Compile and execute the external consumer assembly without friend access. Verify
all set families, both directions, multiple origins, direct precedence, cycles,
literal/composite/converted/binary keys, native Host joins and both existence
forms. Verify exact versus exploratory terminals, required-reference checks for
empty output, closed positions, both navigation directions, null/collation order
and `long.MaxValue` offsets. Exercise Host postprocessor registration orders and
actual distinct EF models. Run both temporary and explicitly installed result
storage and prove scoped cleanup without a new Host transaction. Execution
results are the TRX results of the CI and release runs; this record alone is not
passing evidence.

## Pros and Cons of the Options

### Materialize graph entities and compose the result locally

- Good, because LINQ-to-Objects accepts ordinary CLR projections.
- Bad, because entity and graph materialization increases memory and changes native comparison semantics.
- Bad, because local counts, sorting and filtering defeat the accepted relational contract.

### Expose immutable public queries backed by owned native result relations

- Good, because native comparison and the same read ownership span production and composition.
- Good, because result columns, entity projection and count work are selected explicitly.
- Bad, because native relation lifetime and compiled-model shape must be maintained coherently.

### Execute an existing pair query separately for every candidate

- Good, because an individual pair implementation already exists.
- Bad, because repeated pair traversal and native round trips grow with candidate count.
- Bad, because independent pair views do not establish one complete origin-bearing relation.

## More Information

This implements existing contracts from D-005, D-021, D-030, D-031, D-034 and
D-049. Structural operation support does not imply that temporal or cost execution
has already been bound. Those remain separately recorded delivery families.

### Re-evaluation Triggers

- A provider changes its supported query postprocessing or type-mapping extension contract.
- An accepted query shape cannot retain a qualified native unique order.
- Representative measurements justify a different native producer while preserving the same public contract.

### Decision History

- 2026-11-01: Decision recorded with status proposed.
- 2026-11-01: Recording context: Technical public-result composition recorded as proposed.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: Reverified the existing primary sources and recorded actual retrieval dates;
  preserved the technical decision and original recording/approval history.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Public set scope](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Sets.cs).
- [Relational composition](../../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphQuery.cs).
- [Page terminals](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphQuery.Paging.cs).
- [Native result production](../../src/Doka.EntityFrameworkCore.Graph.MySql/Queries/Results).
- [External public query acceptance](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicQueryContractTests.cs).
- [SCIM consumer](../../samples/Doka.Graph.Scim.Consumer/README.md).

### Sources

- [EF Core 10 query postprocessor factory](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.query.iquerytranslationpostprocessorfactory?view=efcore-10.0) (primary source; retrieved 2026-11-03)
- [EF Core 10 method translator plugins](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.query.imethodcalltranslatorplugin?view=efcore-10.0) (primary source; retrieved 2026-11-03)
- [EF Core query-tag parameterization limits](https://learn.microsoft.com/en-us/ef/core/querying/tags) (primary source; retrieved 2026-11-03)
- [EF Core 10 raw SQL root cache identity](https://github.com/dotnet/efcore/blob/v10.0.0/src/EFCore.Relational/Query/Internal/FromSqlQueryRootExpression.cs) (primary source; retrieved 2026-11-03)
  The tagged source's SQL equality/hash behavior was also checked against the pinned
  EF Core 10.0.14 assembly; the source link itself identifies the 10.0.0 tag.
- [MariaDB 12.3.3 integral cast result type selection](https://github.com/MariaDB/server/blob/mariadb-12.3.3/sql/item_func.h) (primary source; retrieved 2026-11-03)
