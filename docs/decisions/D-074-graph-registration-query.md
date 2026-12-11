---
id: D-074
status: implemented
date: 2026-12-11
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Public read-only query whether context options carry the graph registration"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-074 -- Graph registration query

## Context and Problem Statement

A library on top of Graph, such as a SCIM store adapter, must decide before
the model is built, while checking a supplied model, and while saving whether
the host registered graphs through `UseGraphs()` on its native provider. Graph
itself answers this with the internal options extension. Without a public
answer such a library compares assembly identities, which would also accept
any later options extension from the same assembly.

## Decision Drivers

- Give consumers exactly the condition Graph uses internally.
- Work on options alone: no model, connection, or service provider.
- Keep the public surface minimal and free of data without a named consumer.
- Do not suggest provider or model qualification that only validation proves.

## Considered Options

- Static query `GraphRegistration.IsGraphRegistered(IDbContextOptions)`
- Extension member `HasGraphs()` on `IDbContextOptions`
- Registration descriptor returned by `FindGraphRegistration(IDbContextOptions)`

## Decision Outcome

Chosen option: "Static query `GraphRegistration.IsGraphRegistered(IDbContextOptions)`",
because it states the single fact consumers need with the same condition Graph
uses, and adds neither a member to an EF Core type nor a result type.

### Consequences

- Good, because a consumer no longer depends on assembly identity checks.
- Good, because the query is additive and works before model building.
- Bad, because the answer says nothing about the provider; callers that need
  the provider still ask EF Core.

### Confirmation

- `GraphRegistrationTests`: options with `UseGraphs()` on the MySQL, PostgreSQL,
  SQLite, and SQL Server adapters return true; the same providers without
  `UseGraphs()` and options without a provider return false; repeated calls
  leave the options unchanged; null throws `ArgumentNullException`.

## Pros and Cons of the Options

### Static query `GraphRegistration.IsGraphRegistered(IDbContextOptions)`

- Good, because the name states exactly the registration fact.
- Good, because it is one method on a new static class.
- Bad, because it is less discoverable than an extension member.

### Extension member `HasGraphs()` on `IDbContextOptions`

- Good, because it reads as the counterpart of `UseGraphs()`.
- Bad, because it extends an EF Core type for every caller that imports the
  Graph namespace.
- Bad, because `HasGraphs` suggests model content instead of registration.

### Registration descriptor returned by `FindGraphRegistration(IDbContextOptions)`

- Good, because further facts could be added without a new method.
- Bad, because the extra facts have no named consumer.
- Bad, because callers could read qualification into data that only
  validation establishes.

## More Information

The query returns true exactly when the options carry the graph options
extension that a Graph provider adapter adds through `UseGraphs()`. It builds
no model, opens no connection, resolves no service, and has no side effects.

### Re-evaluation Triggers

- A consumer needs a further registration fact, such as the provider family or
  the effective query defaults.

### Decision History

- 2026-12-11: Decision recorded with status accepted.
- 2026-12-11: Status changed from accepted to implemented.

### Implementation References

- [GraphRegistration.cs](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/GraphRegistration.cs)
- [GraphRegistrationTests.IsGraphRegistered.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Infrastructure/GraphRegistrationTests.IsGraphRegistered.cs)
- [Provider setup](../guides/provider-setup.md#registration)

### Sources

- No external sources; repository evidence only.
