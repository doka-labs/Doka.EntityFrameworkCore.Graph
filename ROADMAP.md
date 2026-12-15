# Roadmap

This roadmap describes intent, not a commitment. Items can change or be dropped; commitments are made only in [Support and qualification](docs/support-and-qualification.md).

Last reviewed on 2026-12-15. The direction and the non-goals cover at least the twelve months after that date.

## Direction

### A line for .NET 11 and EF Core 11

Version 11.0 targets .NET 11 and EF Core 11. Every provider and Doka package
that Graph depends on has a stable version for them; what remains is the
qualification of Graph on that line, with `10.x` continuing on a maintenance
branch.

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
- A request for one of the non-goals with a use case the current packages
  cannot serve.
