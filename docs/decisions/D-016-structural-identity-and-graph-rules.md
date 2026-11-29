---
id: D-016
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Structural identity, graph kind, self-reference and simple/multigraph behavior"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-016 -- Keep scoped identity and explicit structural graph semantics

## Context and Problem Statement

A graph library must distinguish a stored relationship, an allowed
traversal direction and the output view of reachability. Memberships,
family relationships and other consumers can require different graph
kinds. A tree-only or directed-only model cannot stand in for all of
them. A universal library-owned registry could normalize physical
storage, but would force extra identities, lookups and lifecycle work
even when the host already provides suitable keys and participation.

The structural choices in this record were explicitly agreed before
implementation. This record makes their rationale independently
available in the repository. It does not select a measured storage
winner, give CLR equality authority over a database collation, or accept
the proposed technical refinements of other records by implication.

## Decision Drivers

- Preserve directed, undirected and mixed relationships without
  duplicating graph semantics in separate engines.
- Keep complete typed identity and source/tenant/definition separation
  wherever those components are part of the mapping.
- Reuse suitable native host keys and permit isolated nodes without
  mandatory library-owned registry rows.
- Make relationship multiplicity and self-loops explicit, with a small
  ordinary set-based contract.
- Keep normal structural operations independent of cost, validity and
  journey state.
- Centralize rules consumed by queries, mutations, guards and rebuild.

## Considered Options

- Explicit scoped values with selectable graph semantics
- Uniform library-owned node and edge registry

## Decision Outcome

Chosen option: "Explicit scoped values with selectable graph semantics", because
the same structural rules can support the accepted graph kinds and host
identity shapes while avoiding mandatory duplicate identity storage.

The definition selects directed, undirected or mixed semantics once.
Graph-kind changes are planned host/mapping migrations. The complete
scoped node and edge identities, configured participation and qualified
key comparison govern all consumers. Self-loops are rejected by default
and can be explicitly enabled. Ordinary graphs have simple-edge set
semantics; an explicitly selected multigraph gives parallel relationships
independent identities and data.

### Consequences

- Good, because the host can retain native keys and lifecycle ownership
  while the graph keeps exact full-scope references.
- Good, because queries, mutations, pair guards and maintenance share one
  direction/multiplicity contract.
- Good, because optional cost/time/journey behavior need not burden the
  ordinary structural path.
- Bad, because mappings must qualify native equality, participation and
  identity components instead of assuming one universal schema.
- Bad, because database constraints and protected writers need their own
  evidence that they enforce the shared logical signature atomically.

### Confirmation

The required structural checks are the accepted V033-V045, V058,
V083-V089, V104, V107, V117 and V126 contracts in
[D-005](D-005-contract-and-acceptance-case-traceability.md), together with
the initial [coverage ledger](../evidence/coverage.md). They include:

- Construct each graph kind; reject unknown enum values and an edge kind
  that the definition does not permit.
- Reject self-loops by default; permit them only under the selected
  graph rule, using the qualified key comparer.
- Keep A->B different from B->A; make A--B and B--A one simple logical
  undirected relationship; keep directed and undirected relationships
  independent in a mixed graph.
- Preserve full graph scope and every required node-key component,
  including resource kind where relevant. Matching local values in
  different graph instances must not compare as one reference.
- Check isolated-node participation and reflexive zero-edge reachability
  independently of whether any edge exists.
- Retain independently identified multiedges and their original edge
  references when traversal expands an undirected edge in two directions.

These are acceptance requirements. Native database integrity and complete
query/mutation qualification remain pending until executed evidence is
recorded; the presence of value types alone does not satisfy them.

## Pros and Cons of the Options

### Explicit scoped values with selectable graph semantics

- Good, because matching host keys and participation can be used without
  an obligatory second node/graph registry.
- Good, because true parallel relationships can carry independent data
  and deletion identity instead of being reduced to a counter.
- Bad, because the mapping must distinguish native host identity,
  canonical graph key and physical original-edge locator where they
  differ.
- Bad, because an undirected simple signature needs a qualified atomic
  uniqueness realization; a CLR hash or arbitrary component ordering is
  insufficient.

### Uniform library-owned node and edge registry

- Good, because one physical registry can offer uniform narrow endpoints
  and central participation records for heterogeneous host tables.
- Good, because uniform generated edge identities can simplify physical
  locator shape.
- Bad, because suitable existing native keys still acquire duplicate
  rows, lookup indexes, writes and lifecycle coordination.
- Bad, because a registry row alone does not prove that its host resource
  still exists or belongs to the active graph population.

## More Information

#### Graph kind, direction and coexistence

An undirected original relationship permits traversal in both directions
without becoming two independently mutable relationships. A directed
edge does not acquire a stored opposite edge when queried backwards.
Two opposite directed relationships remain independent. In a mixed graph
the structural edge kind is part of a simple logical signature; business
relationship kinds stay typed edge data. Multiple independently
identifiable relationships use multigraph mode.

#### Reachability and self-reference

Reachability is reflexive for an admitted existing node: the empty path
has zero edges. Listing other reachable nodes excludes the anchor unless
its inclusion is explicitly requested. This output choice does not
change the underlying relation. A self-loop is a stored relationship and
has a separate opt-in rule; a graph does not need a self-loop to support
reflexive reachability.

#### Identity, participation and physical comparison

A full graph address includes every definition/store/instance component
not already fixed by its binding. Node keys include every component
required to disambiguate the population. Host-object reference identity,
names, credentials and local account links are not substitutes.

Node existence comes from the explicitly qualified host population or
participation mapping, independently of edge endpoints. Host entities
need no graph base class or mandatory marker interface. A separate
typed GraphAccess entry selects the graph definition; custom ID wrappers
remain optional.

Native key components, converter semantics and database comparison must
remain consistent through lookup, visited sets, deduplication, unique/FK
enforcement and maintenance. A CLR value reference can expose its own
ordinary value equality, but a database execution route must explicitly
qualify the comparer it uses. Hashes, string concatenation, lossy key
serialization and componentwise minimum/maximum do not replace complete
native identity.

Compact node identifiers remain an explicit productive option for broad
keys, with their full lookup, write and lifecycle cost. They are not a
mandatory public identity or an automatic write-on-read mechanism.

### Re-evaluation Triggers

- A new consumer requires a graph kind or multiplicity contract outside
  the three selected kinds and explicit multigraph mode.
- A qualified converter/collation cannot preserve the shared identity
  contract through CLR and native execution.
- An intended operation cannot retain original edge identity through
  direction expansion or physical compaction.
- A lifecycle change would make isolated-node participation or full
  scope ambiguous.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: Earlier explicit user choices for graph kinds, reflexive reachability, opt-in self-loops, simple/multigraph behavior, coexistence and full scoped identity recorded together. This is the repository recording date, not an invented earlier approval timestamp.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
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

- [GraphRules](../../src/Doka.Graph/Structure/GraphRules.cs), [graph kinds](../../src/Doka.Graph/Structure/GraphKind.cs) and [edge kinds](../../src/Doka.Graph/Structure/EdgeKind.cs) implement the initial structural value rules.
- [GraphReference](../../src/Doka.Graph/Identity/GraphReference.cs), [NodeReference](../../src/Doka.Graph/Identity/NodeReference.cs), [EdgeReference](../../src/Doka.Graph/Identity/EdgeReference.cs) and [SimpleEdgeKey](../../src/Doka.Graph/Identity/SimpleEdgeKey.cs) provide typed values and explicit comparer factories; a qualified native binding remains a separate requirement.
- [Structural rule tests](../../tests/Doka.Graph.Tests/Structure/GraphRulesTests.cs) and [reference tests](../../tests/Doka.Graph.Tests/Identity/GraphReferenceTests.cs) exercise the initial value layer; they do not establish complete graph query or native integrity qualification.
- [Structural contract and acceptance groups](D-005-contract-and-acceptance-case-traceability.md) retain the detailed accepted behavior and pending native/algorithm checks.
- [Rule owners and consumers](../architecture.md) identify the shared structural responsibility.
- [Coverage and evidence](../evidence/coverage.md) distinguish implemented values from complete graph runtime qualification.

### Sources

- No external sources; repository evidence only.
