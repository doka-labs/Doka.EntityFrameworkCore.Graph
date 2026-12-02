---
id: D-072
status: implemented
date: 2026-12-01
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Typing of graph, node and edge keys inside the provider-neutral native engine"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-072 -- Typed key carriers in the native engine

## Context and Problem Statement

The public API is generic over the graph, node and edge key types, for example
`GraphAccess<TGraphKey, TNodeKey>`. Below it, one provider-neutral engine serves
every configured key type through shared stores, dialects, host views and
runtime key descriptors. Until now that engine passed keys as `object`: the
mutation store exposed `object GraphKey`, dialects took `object graphKey`, row
readers took `object? keyValue`, and two node index paths cast the value back
with `(TGraphKey)graphKey`. Nothing stopped a node key from reaching a
parameter that expected a graph key, and a wrong type surfaced only at run time.

How should keys stay typed inside the engine without making every store,
dialect and host view generic?

## Decision Drivers

- Graph, node and edge keys cannot be confused at compile time.
- A key keeps its configured CLR type until it is split into mapped column
  values for EF Core and ADO.NET, which accept only `object`.
- Shared stores and host views keep serving several key types in one
  operation.
- No allocation regression: the graph key carrier is created once per
  binding, and node and edge key carriers once per request.

## Considered Options

- Typed key carriers
- Generic engine over all key types
- Keep `object` keys with a WHY at each site

## Decision Outcome

Chosen option: "Typed key carriers", because they make the key kinds distinct
types and keep the configured key type until the column boundary, while the
shared non-generic engine structure stays intact.

The carriers are `GraphKeyValue` with the subtypes `GraphInstanceKey` for graph
keys and `GraphSourceKey` for node and edge keys. Each has one sealed generic
form, `GraphInstanceKey<TGraphKey>` and `GraphSourceKey<TKey>`, that holds the
typed value. Typed code creates a carrier with `Of`; the graph key carrier is
cached on `GraphReferenceBinding<TGraphKey>` and `GraphExecutionBinding<TGraphKey>`.
Keys that EF Core supplies as tracked, composed or read values enter through
`FromTracked`, which checks the configured type once. `Split` turns a carrier
into mapped column values, and `UntypedValue` is read only at EF Core and
ADO.NET members that accept values as `object`, such as parameter binding and
value comparers. `Require<T>` replaces the former casts and fails with a
precise message when a carrier holds another key type.

### Consequences

- Good, because graph, node and edge keys are separate types in every engine
  signature, including the provider dialects and the MySQL adapter.
- Good, because a key reaching an `object` parameter is visible as an explicit
  `UntypedValue` access.
- Good, because requests create each key carrier once, so a value-type key is
  no longer boxed at every engine call, and change recording checks the key
  type statically without a carrier.
- Bad, because the carrier converts to `object` implicitly like any class, so
  the compiler alone does not catch it; the check below does.

### Confirmation

- All test projects pass locally: core, EF Core, benchmarks, providers on
  SQLite and PostgreSQL 15 to 19, migrations, SafeMigrations, and the MySQL,
  consumer and coexistence suites on MariaDB 12.3 and MySQL 8.4.
- A Roslyn check over `src` and the test projects reports no implicit
  conversion of a carrier to `object` except `ReferenceEquals` identity
  comparisons and one `ArgumentNullException.ThrowIfNull`, and no generic call
  instantiated with a carrier type other than `ConfigureAwait`, delegates and
  collection materialization.
- BenchmarkDotNet `--job short` on SQLite in memory, three runs each against
  the previous commit, allocated bytes per operation: local write with string
  keys 521.3, 525.6 and 524.5 KB before, 517.8, 521.5 and 519.9 KB after; host
  save with string keys 80.4 to 81.6 KB before and 80.4 to 81.2 KB after; bulk
  creation of 129 edges with `long` keys 24.53 to 24.96 MB before and 24.67 to
  24.98 MB after, which is within the run-to-run spread.
- Pending: the hosted SQL Server lane.

## Pros and Cons of the Options

### Typed key carriers

- Good, because the three key kinds are distinct types.
- Good, because the change is local to engine signatures and leaves the store
  and host view structure unchanged.
- Bad, because inside a carrier the value is typed, but the descriptor-driven
  column split still produces `object?` values.

### Generic engine over all key types

- Good, because keys stay typed without a carrier.
- Bad, because shared owners and host views would need a non-generic base for
  every generic store, which splits one transactional owner into several types.
- Bad, because nearly every internal signature of the engine would change.

### Keep `object` keys with a WHY at each site

- Good, because nothing changes.
- Bad, because it keeps the confusion between key kinds that the standard
  forbids.

## More Information

Column values remain `object?` because EF Core exposes the values of mapped
properties as `object`, for example in `IProperty` value access,
`RelationalTypeMapping.CreateParameter` and `DbParameter.Value`. Typing those
values is a separate decision.

### Re-evaluation Triggers

- A profiler run shows the per-operation carrier allocation on a hot path.
- The engine gains a generic store per key type for another reason.

### Decision History

- 2026-11-30: Decision recorded with status proposed.
- 2026-12-01: The decision-maker accepted the decision.
- 2026-12-01: Status changed from proposed to accepted.
- 2026-12-01: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7 with no failures; all seven portable
  targets (SQLite file and in-memory, PostgreSQL 15 to 19) with no failures; the
  explicit native, portable and benchmark lanes (117, 409 and 28 cases) with no
  failures; the consumer and coexistence suites on all six engines with no
  failures after one rerun of a coexistence lane whose container reaper did not
  start under parallel load; and a JetBrains inspection run with no findings.
  SQL Server native execution is not claimed.
- 2026-12-01: Status changed from accepted to implemented.

### Implementation References

- `src/Doka.EntityFrameworkCore.Graph/Access/GraphKeyValue.cs`
- `src/Doka.EntityFrameworkCore.Graph/Access/GraphInstanceKey.cs`
- `src/Doka.EntityFrameworkCore.Graph/Access/GraphSourceKey.cs`

### Sources

- No external sources; repository evidence only.
