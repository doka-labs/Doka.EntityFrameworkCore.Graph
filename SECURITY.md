# Security policy

Reporting channels, response targets, and disclosure follow the [Doka Labs security policy](https://github.com/doka-labs/.github/blob/main/SECURITY.md). This file adds what applies to Doka.EntityFrameworkCore.Graph only.

## System and scope

The scope covers the six packages that `.github/release-policy.json` ships:

- `Doka.Graph`, the graph semantics and algorithms without EF Core;
- `Doka.EntityFrameworkCore.Graph`, which maps graphs onto the EF Core model of
  an application and runs queries, mutations and maintenance in its database;
- `Doka.EntityFrameworkCore.Graph.MySql`, `.Postgres`, `.Sqlite` and
  `.SqlServer`, the provider adapters that execute that work natively;
  `.MySql` also carries the assembly that installs the change journal through
  SafeMigrations.

The samples, benchmarks, tests and release workflows of this repository are
not shipped.

## Threat model and trust boundaries

The [security design](docs/security/security-design.md#trust-boundaries)
describes each boundary:

- B1 graph data: rows of the application database that a graph reads.
- B2 request inputs: references, keys, filters, budgets, page positions and
  version proofs that the application passes, possibly from its own clients.
- B3 configuration: the EF Core model, graph definitions and options of the
  application.
- B4 native execution: the SQL that Graph sends through the connection and
  transaction of the application.
- B5 diagnostics: activities and metrics that Graph publishes.
- B6 package supply: the packages on nuget.org.

## Security invariants

1. Graph sends application values to the database as command parameters and
   names tables and columns only through the identifier quoting of the EF Core
   provider
   ([assurance case](docs/security/security-design.md#values-reach-the-database-only-as-parameters)).
2. An imported page position or version proof is checked against its format,
   version and binding before any native IO, and a failed check ends the call
   with `InvalidPosition` or `InvalidVersionProof`
   ([assurance case](docs/security/security-design.md#imported-positions-and-proofs-are-checked-before-io)).
3. An exact query never reports an incomplete answer as complete; a budget
   stop ends an exact call with `BudgetExceeded` and an exploratory call with
   a partial result
   ([assurance case](docs/security/security-design.md#budget-stops-are-never-complete-answers)).
4. Graph never commits, starts or replaces the transaction of the application
   ([assurance case](docs/security/security-design.md#the-application-owns-its-transaction)).
5. Activities and metrics carry no key, value or mapped name of the
   application
   ([assurance case](docs/security/security-design.md#diagnostics-disclose-no-graph-values)).

## Reportable findings and severity context

Severities follow the qualitative scale of
[CVSS](https://www.first.org/cvss/v3.1/specification-document#Qualitative-Severity-Rating-Scale).

| Finding | Severity | Reason |
| --- | --- | --- |
| A request input reaches the SQL text of a command instead of a parameter | Critical | breaks invariant 1; a client can change the statement |
| A crafted page position or version proof reads or writes rows outside the query or graph it was issued for | High | breaks invariant 2 and the isolation of graph instances |
| An exact query returns or pages an incomplete result as complete after a budget stop | Medium | breaks invariant 3; the application acts on a wrong answer |
| Graph commits, rolls back or replaces the transaction of the application | High | breaks invariant 4 and the atomicity the application relies on |
| An activity tag or metric dimension contains a key, value or mapped name | Medium | breaks invariant 5 and discloses data to a telemetry backend |
| A graph of one instance or tenant becomes visible in another through Graph | High | breaks the scope of graph references |
| A published package differs from the source of its signed tag | Critical | the supply chain no longer proves what applications run |

## Exclusions and ownership

- Budgets the application leaves unset: a search without a limit can use the
  time and memory its graph needs; the application chooses the limits.
- Access control to graph data: Graph reads what the EF Core model, its global
  query filters and the database permissions of the connection allow.
- Values the application logs itself, and the SQL logging of EF Core or the
  provider, which the application configures.
- Vulnerabilities of EF Core, the database providers, the drivers or the
  database engines; they belong to their projects.
- The integrity of page positions and version proofs against a client that
  holds a valid one: they are checked, not signed, and grant no access beyond
  the query that accepts them.

## Limitations and compensating controls

- Budgets have no default; the
  [secure deployment requirements](docs/security/security-design.md#secure-deployment-requirements)
  list what to set for requests from untrusted clients.
- SQL Server is a secondary target; the
  [support document](docs/support-and-qualification.md#evidence-boundaries)
  states which of its routes run natively.
- After a failed write, `GraphFailures.Inspect` reports whether the transaction
  of the application stays usable; `Unknown` means that no safe continuation
  is known ([errors guide](docs/guides/errors.md#state-after-a-failed-write)).

## Supported versions

Which versions receive security fixes is stated in
[Support and qualification](docs/support-and-qualification.md#maintenance).
