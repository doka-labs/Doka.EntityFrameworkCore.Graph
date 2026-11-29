# Roadmap

This roadmap describes intent, not a commitment. Items can change or be dropped; commitments are made only in [Support and qualification](docs/support-and-qualification.md).

## Direction

- **A line for .NET 11 and EF Core 11:** follows when the Doka packages that
  Graph depends on and is tested with offer such a line.
- **Native SQL Server qualification:** native runs of the routes that
  [D-015](docs/decisions/D-015-secondary-sql-server-investment.md) qualifies,
  on an x64 container host.

## Explicit non-goals

- **A maintained dynamic reachability index as the default:** the study
  showed feasibility but no IO advantage over the on-demand route, so the
  product default stays exact on-demand evaluation
  ([D-064](docs/decisions/D-064-dynamic-reachability-study-outcome.md)).
- **Full SQL Server parity regardless of cost:** SQL Server receives the
  shared routes and small isolated adaptations, not a separate subsystem
  ([D-015](docs/decisions/D-015-secondary-sql-server-investment.md)).
- **Resumable searches:** one call has one completion; there is no public
  resume or search session
  ([D-002](docs/decisions/D-002-shared-search-resource-accounting.md)).
- **A text grammar for recurrences:** recurrences are typed UTC and calendar
  rules, not RFC 5545 text
  ([D-005](docs/decisions/D-005-contract-and-acceptance-case-traceability.md)).
- **Saving or retrying on behalf of the application:** Graph never calls
  `SaveChanges`, commits or retries; the Host owns its transaction
  ([provider setup](docs/guides/provider-setup.md#retry-ownership)).

## Review triggers

- A new major version of .NET or of EF Core.
- A .NET 11 line of a Doka package that Graph depends on.
- A request for one of the non-goals with a use case the current packages
  cannot serve.
- The release of the first stable version.
