---
id: D-075
status: implemented
date: 2026-12-11
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Self pairs of connection queries for paths of at least one edge"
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
`IncludingSelfPairs()` and keeps every other contract.

### Consequences

- Good, because consumers get the closure in one query with the usual pair type.
- Good, because the existing modes and their results stay unchanged.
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

### Re-evaluation Triggers

- A consumer needs the cyclic mode for reachability deltas of mutations.
- The common reverse existential candidate gains a seed-free reverse union.

### Decision History

- 2026-12-11: Decision recorded with status accepted.
- 2026-12-11: Status changed from accepted to implemented.

### Implementation References

- [GraphConnectionQuery.cs](../../src/Doka.EntityFrameworkCore.Graph/Queries/Sets/GraphConnectionQuery.cs)
- [GraphRelationalSetProducer.Production.cs](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetProducer.Production.cs)
- [ProviderCyclicSelfPairTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Providers.Tests/ProviderCyclicSelfPairTests.cs)

### Sources

- No external sources; repository evidence only.
