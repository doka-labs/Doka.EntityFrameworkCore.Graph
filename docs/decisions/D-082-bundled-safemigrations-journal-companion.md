---
id: D-082
status: implemented
date: 2026-12-14
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Deliver the typed SafeMigrations journal handler without a SafeMigrations dependency for ordinary hosts"
supersedes: []
superseded-by: []
amends: ["D-080"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-082 -- Bundled SafeMigrations journal companion

## Context and Problem Statement

[D-080](D-080-transactional-change-journal.md) installs the MySQL and MariaDB
change journal through EF migrations. SafeMigrations rejects the raw journal
SQL because it cannot establish ownership or verify a complete installation.
SafeMigrations 10.8.0 accepts typed extension groups instead. The handler for
the journal group must reference SafeMigrations, while most Graph hosts never
use SafeMigrations and must not acquire it as a dependency.

## Decision Drivers

- Ordinary EF hosts keep a dependency graph without SafeMigrations.
- A host that registers MySQL SafeMigrations gets the typed handler without an
  extra Graph package, reference or registration.
- The handler only runs against the SafeMigrations contract it was qualified
  with.

## Considered Options

- Reference SafeMigrations.MySql from Graph.MySql
- Ship the handler as a separate Graph package
- Bundle the handler in Graph.MySql behind a conditional buildTransitive import

## Decision Outcome

Chosen option: "Bundle the handler in Graph.MySql behind a conditional buildTransitive import",
because it adds no dependency for ordinary hosts and needs no extra package or
registration for guarded hosts.

### Consequences

- Good, because the package manifest of Graph.MySql names no SafeMigrations
  package; the import adds the companion only when the resolved compile assets
  contain SafeMigrations.MySql from 10.8.0 up to, but excluding, 11.0.0.
- Good, because the companion and the provider always share one version, which
  their private friend ABI requires.
- Bad, because a package import that selects an assembly is less visible than a
  package reference; consumers must keep the buildTransitive assets enabled.
- Bad, because the companion is no lib asset, so its PDB is embedded instead of
  being published to a symbol server.

### Confirmation

Run `tests/Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests` on the
MariaDB and MySQL profiles: typed installation, replay, drift refusal and
retirement, both registration orders and context isolation. Run
`eng/verify-journal-package.sh` against packed packages: the ordinary consumer
contains no SafeMigrations assembly or dependency, the guarded consumer loads
the companion, and a rebuild replaces stale companion bytes.

## Pros and Cons of the Options

### Reference SafeMigrations.MySql from Graph.MySql

- Good, because the handler is an ordinary project reference.
- Bad, because every Graph.MySql host acquires SafeMigrations and its
  transitive dependencies.

### Ship the handler as a separate Graph package

- Good, because the dependency is explicit and visible in the host project.
- Bad, because guarded hosts need a further package whose version must match
  Graph.MySql exactly, and forgetting it fails only at scaffolding time.

### Bundle the handler in Graph.MySql behind a conditional buildTransitive import

- Good, because hosts install nothing beyond the two packages they already use.
- Bad, because the import logic must select the assembly from resolved assets
  and keep the copied file current.

## More Information

The companion lives in `src/` with its own public API baseline but sets
`IsPackable` to false; Graph.MySql packs its output under
`buildTransitive/optional/<framework>/`.

### Re-evaluation Triggers

Revisit before qualifying a SafeMigrations major other than 10, before adding a
second target framework, or when a host cannot keep buildTransitive assets.

### Decision History

- 2026-12-14: Decision recorded with status proposed.
- 2026-12-14: Status changed from proposed to accepted.
- 2026-12-14: Status changed from accepted to implemented.

### Implementation References

- [Companion project](../../src/Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations/Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.csproj)
- [Packing target](../../src/Doka.EntityFrameworkCore.Graph.MySql/Doka.EntityFrameworkCore.Graph.MySql.csproj)
- [Conditional import](../../src/Doka.EntityFrameworkCore.Graph.MySql/Doka.EntityFrameworkCore.Graph.MySql.targets)
- [Integration tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests/GraphJournalIntegrationTests.cs)
- [Package consumer check](../../eng/verify-journal-package.sh)
- [Host guide](../guides/migrations.md#guarded-journal-integration)

### Sources

- No external sources; repository evidence only.
