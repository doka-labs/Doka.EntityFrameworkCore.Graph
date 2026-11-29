# Support and qualification

## Product baseline

All six packages target `net10.0` (`Directory.Build.props`). Their direct
dependencies, with the lowest version NuGet resolves and the upper bound of the
supported framework line:

| Package | Dependency | Version range |
| --- | --- | --- |
| `Doka.Graph` | none | |
| `Doka.EntityFrameworkCore.Graph` | `Doka.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph` | `Microsoft.EntityFrameworkCore.Relational` | `[10.0.15, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.MySql` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.MySql` | `Doka.EntityFrameworkCore.MySql` | `[10.7.0, 10.8.0)` |
| `Doka.EntityFrameworkCore.Graph.MySql` | `MySqlConnector` | `[3.0.0, 4.0.0)` |
| `Doka.EntityFrameworkCore.Graph.Postgres` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.Postgres` | `Npgsql.EntityFrameworkCore.PostgreSQL` | `[10.0.4, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | `Microsoft.EntityFrameworkCore.Sqlite` | `[10.0.15, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | `Microsoft.EntityFrameworkCore.SqlServer` | `[10.0.15, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | `System.Security.Cryptography.Pkcs` | `[10.0.15, 11.0.0)` |

The exact upper bounds are prerelease-exclusive (`11.0.0-0`); a package of the
next framework major is never selected.

## Framework release lines

| Line | Branch | Framework | Versions | Status |
| --- | --- | --- | --- | --- |
| main | `main` | .NET 10, EF Core 10 (generally available) | `10.x`, stable and pre-release | active |

A line for .NET 11 follows when its Doka dependencies offer one.

## Platform matrix

| Component | Supported | Tested |
| --- | --- | --- |
| .NET 10 | yes | yes, SDK 10.0.404 |
| Operating systems that .NET 10 supports | yes | macOS on arm64 |
| MariaDB 10.11, 11.4, 11.8 and 12.3 (`Doka.EntityFrameworkCore.MySql` 10.7.0) | yes, primary | yes, each engine |
| MySQL 8.4 and 9.7 (`Doka.EntityFrameworkCore.MySql` 10.7.0) | yes | yes, each engine |
| PostgreSQL 15, 16, 17 and 18 (`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4) | yes | yes, each engine |
| SQLite 3.46.1 or later, file and in-memory (`Microsoft.EntityFrameworkCore.Sqlite` 10.0.15) | yes | yes, both forms |
| SQL Server 2019, 2022 and 2025 (`Microsoft.EntityFrameworkCore.SqlServer` 10.0.15) | secondary, with the routes that [D-015](decisions/D-015-secondary-sql-server-investment.md) qualifies | build and offline schema only; native runs need an x64 container host |
| `Doka.EntityFrameworkCore.NestedSet.MySql` 10.4.0 in the same model | yes | yes, both registration orders on each MySQL and MariaDB engine |
| `Doka.EntityFrameworkCore.SafeMigrations` 10.7.3 adapters | yes, optional | yes, generated and executed migrations |
| Trimming and native AOT | not qualified | no |

The exact images of the database engines are pinned in
`docker/database-images.Dockerfile`. Package version compatibility alone
establishes no support for an engine, operation or mapping; support means the
operation, mapping and options combinations the tests below execute.

## Maintenance

Only the latest release receives fixes.

## Test ownership

| Area | Test project | Targets |
| --- | --- | --- |
| Graph semantics and algorithms without EF Core | `tests/Doka.Graph.Tests` | none |
| Shared EF Core mapping, queries, mutations and maintenance | `tests/Doka.EntityFrameworkCore.Graph.Tests` | SQLite, MySQL model metadata without a server |
| Native MySQL and MariaDB routes, studies | `tests/Doka.EntityFrameworkCore.Graph.MySql.Tests` | one engine per process, `DOKA_GRAPH_TEST_TARGET` |
| PostgreSQL, SQLite and SQL Server routes | `tests/Doka.EntityFrameworkCore.Graph.Providers.Tests` | `DOKA_GRAPH_PROVIDER_TARGET` |
| Public API as consumers use it | `tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests` | `DOKA_GRAPH_TEST_TARGET` |
| NestedSet in the same model | `tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests` | `DOKA_GRAPH_TEST_TARGET` |
| Generated EF Core migration chains | `tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests` | `DOKA_GRAPH_MIGRATION_TARGET` |
| SafeMigrations composition | `tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests` | `DOKA_GRAPH_MIGRATION_TARGET` |
| Packages and package consumers | `tests/Doka.EntityFrameworkCore.Graph.Packaging.Tests` | none |
| Benchmark profiles | `tests/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests` | none; explicitly selected cases start MariaDB |

The writer for the recovery studies,
`tests/Doka.EntityFrameworkCore.Graph.MySql.StudyWriter`, is a helper
application of the MySQL tests and no test project.

Without a selection, the MySQL, consumer and coexistence suites use MariaDB
12.3; the portable suite uses both SQLite forms and PostgreSQL 15 to 18; the
migration suites use the native default, both SQLite forms and PostgreSQL 18.

| Variable | Values |
| --- | --- |
| `DOKA_GRAPH_TEST_TARGET` | `mariadb1011`, `mariadb114`, `mariadb118`, `mariadb123`, `mysql84`, `mysql97`, `all-mariadb`, `all-mysql`, `all` |
| `DOKA_GRAPH_PROVIDER_TARGET` | `sqlite`, `sqlite-memory`, `postgres15`, `postgres16`, `postgres17`, `postgres18`, `all` (the six primary targets), `sqlserver`, comma-separated |
| `DOKA_GRAPH_MIGRATION_TARGET` | the aliases of both variables above, comma-separated; `all` excludes SQL Server |

## Required behavioral coverage

Tests cover every public operation family on every primary engine of the
platform matrix: mapping and identity, direct neighbors, reachability, paths,
exact costs, validity and recurrence, journeys, single and bulk mutations,
atomic groups and net effects, Host saves, node and instance lifecycle,
validation, write-paused and online rebuilding, node indexes, budgets, errors
and diagnostics. Each family is checked against an independent expectation,
including failure, cancellation, rollback and cleanup paths.

## Performance evidence

`benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks` measures the documented
workloads ([benchmarks](../benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks/README.md)); the reports are in
[performance](performance/). The measurements are diagnostic and no gate; the
benchmark tests check their structure and that each profile returns the
expected results.

## Local verification levels

| Level | Command | Covers |
| --- | --- | --- |
| Quick | `dotnet build Doka.EntityFrameworkCore.Graph.slnx --configuration Release` | compilation, analyzers, the public API files |
| Core | `dotnet test --project tests/Doka.Graph.Tests --configuration Release` | graph semantics and algorithms |
| Shared EF Core | the core command for `tests/Doka.EntityFrameworkCore.Graph.Tests` | mapping, queries and mutations on SQLite |
| Database | the core command for each database test project, once per engine | every engine of the platform matrix; needs Docker |
| Full | every command in the [contributing guide](../CONTRIBUTING.md#tests) | the complete functional qualification |

## Evidence boundaries

- The tests have run on macOS on arm64; Linux and Windows are not exercised yet.
- The database tests cover the engine versions of the platform matrix, not
  other patch versions or cloud variants of the engines.
- SQL Server has no native run; its routes are built and their schemas
  generated, which does not establish execution on an engine.
- Load runs, implementation comparisons and studies run only when selected
  explicitly; an ordinary run does not include them.
- Coverage shows which lines ran, not that every result was checked.
- The benchmarks show the cost on one machine, not on the machine of an
  application.
- The [evidence ledger](evidence/coverage.md) records dated qualification runs;
  an entry applies to the source and packages of its date.

## Adding or updating support

1. Change the version in `Directory.Packages.props`, or the image tag and
   index digest in `docker/database-images.Dockerfile`.
2. For a new database engine, add its stage to
   `docker/database-images.Dockerfile` and its alias to the fixture resolver of
   the affected test projects.
3. Restore with `dotnet restore Doka.EntityFrameworkCore.Graph.slnx` to update
   the lock files, and run the tests of the affected projects on the engine.
4. Update the platform matrix of this document and, for a change of the
   dependencies of a package, the product baseline.
