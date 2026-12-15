---
id: D-075
status: implemented
date: 2026-12-12
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Self pairs of connection queries and reachability deltas for paths of at least one edge"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-075 -- Cyclic self pairs

## Context and Problem Statement

`ConnectionsFrom` and `ConnectionsTo` return pairs without self pairs, and
`IncludingSelfPairs()` adds every selected end as a pair with itself, isolated
nodes included. A consumer such as a SCIM group membership needs the transitive
closure with at least one edge: a node pairs with itself exactly when a
non-empty path leads back to it, and such a pair is direct exactly for a self
edge. Without a Graph answer the consumer combines several queries.

The same consumer maintains that closure from the reachability delta of its
mutation groups. `GraphReachabilityDeltaRequest` offers only
`IncludingSelfPairs()`: without it a self pair that a group closes or opens is
missing, and with it every selected node is paired with itself before and after
the group, so a cyclic change never appears as a change.

## Decision Drivers

- Return the closure over paths of at least one edge exactly.
- Keep the pair result, paging, counts, and positions of connection queries.
- Keep the existing modes unchanged and make an ambiguous combination fail.
- Avoid a second query family with its own test and documentation matrix.

## Considered Options

- Modifier `IncludingCyclicSelfPairs()` on the connection query
- Enumeration argument `SelfPairs(...)` replacing the modifiers
- Separate operators `PathConnectionsFrom` and `PathConnectionsTo`

## Decision Outcome

Chosen option: "Modifier `IncludingCyclicSelfPairs()` on the connection query",
because it adds exactly the missing mode to the existing query in the style of
`IncludingSelfPairs()` and keeps every other contract. The reachability delta
request offers the same modifier with the same meaning for its initial and final
relation.

### Consequences

- Good, because consumers get the closure in one query with the usual pair type.
- Good, because the existing modes and their results stay unchanged.
- Good, because a reachability delta reports a self pair exactly when a group
  closes or opens the last path of at least one edge back to the node, so a
  consumer maintains the closure from the delta alone.
- Bad, because two self-pair modifiers exist; combining them throws
  `InvalidOperationException` instead of applying a silent precedence.
- Bad, because a cyclic query does not use the common reverse existential
  candidate, whose union seeds every target as reached and cannot tell a cyclic
  self pair from a seed; it runs the ordinary pair production.

### Confirmation

- `ProviderCyclicSelfPairTests` on every selected native target, with both
  existential strategies: a cycle without a self edge yields an indirect self
  pair; a self edge yields a direct self pair; an isolated node yields none;
  several targets yield their pairs per target; parallel edges yield one pair;
  forward and reverse directions agree; without the modifier no self pair is
  returned, with `IncludingSelfPairs()` every selected end is returned; both
  combination orders throw and repeating the cyclic modifier is accepted.
- `ProviderCyclicSelfPairDeltaTests` and `GraphCyclicSelfPairDeltaTests` on
  every selected native target, with and without a maintained adjacency and
  with both initial-view captures: the delta equals the difference of the
  cyclic connection relation before and after the group; closing and opening a
  two-cycle adds and removes both self pairs; adding and removing a self edge
  adds and removes its self pair and reports the edge as a direct change; a
  self edge on an existing cycle and removing an alternative path of a cycle
  that stays closed report no pair; an isolated node yields no self pair;
  closing and opening a cycle in one group yields an empty net delta; source and
  target filters keep the selected self pair; both combination orders throw and
  repeating the cyclic modifier is accepted.

## Pros and Cons of the Options

### Modifier `IncludingCyclicSelfPairs()` on the connection query

- Good, because it matches `IncludingSelfPairs()` and keeps the query type.
- Good, because the name states the semantics.
- Bad, because the combination with `IncludingSelfPairs()` needs a rule.

### Enumeration argument `SelfPairs(...)` replacing the modifiers

- Good, because one place holds the rule and no combination exists.
- Bad, because `IncludingSelfPairs()` would remain as a second way to the same
  result.

### Separate operators `PathConnectionsFrom` and `PathConnectionsTo`

- Good, because the definition as closure over non-empty paths is explicit.
- Bad, because it duplicates the connection query surface with its own paging,
  count, and explore matrix.

## More Information

The relational pair production keeps the seed pairs out of the visited pairs in
the cyclic mode. A self pair therefore exists only when an expansion reaches the
origin again, and it carries the direct flag of the first expansion exactly when
the origin has an admitted self edge. All other pairs are produced as before.

A reachability delta captures its initial and final relation with the same pair
production, in the cyclic mode when the request selects it. The reconstructed
initial view keeps the seed pairs out of its visited pairs in the same way.

### Re-evaluation Triggers

- The common reverse existential candidate gains a seed-free reverse union.

### Decision History

- 2026-12-11: Decision recorded with status accepted.
- 2026-12-11: Status changed from accepted to implemented.
- 2026-12-12: Extended to reachability deltas of mutations, a named
  re-evaluation trigger, because SCIM maintains its membership closure from
  the delta.

### Implementation References

- [GraphConnectionQuery.cs](../../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphConnectionQuery.cs)
- [GraphRelationalSetProducer.Production.cs](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.Production.cs)
- [ProviderCyclicSelfPairTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Queries/ProviderCyclicSelfPairTests.cs)
- [GraphReachabilityDeltaRequest.cs](../../src/Doka.EntityFrameworkCore.Graph/Mutations/GraphReachabilityDeltaRequest.cs)
- [GraphRelationalMutationDelta.cs](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphRelationalMutationDelta.cs)
- [MySqlGraphMutationDelta.cs](../../src/Doka.EntityFrameworkCore.Graph.MySql/Mutations/MySqlGraphMutationDelta.cs)
- [ProviderCyclicSelfPairDeltaTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/Mutations/ProviderCyclicSelfPairDeltaTests.cs)
- [GraphCyclicSelfPairDeltaTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphCyclicSelfPairDeltaTests.cs)

### Sources

- No external sources; repository evidence only.
