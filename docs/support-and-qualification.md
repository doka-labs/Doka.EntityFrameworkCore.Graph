# Support and qualification

## Product baseline

All six packages target `net10.0` (`Directory.Build.props`). Their direct
dependencies, with the lowest version NuGet resolves and the upper bound of the
supported framework line:

| Package | Dependency | Version range |
| --- | --- | --- |
| `Doka.Graph` | none | |
| `Doka.EntityFrameworkCore.Graph` | `Doka.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph` | `Microsoft.EntityFrameworkCore.Relational` | `[10.0.16, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.MySql` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.MySql` | `Doka.EntityFrameworkCore.MySql` | `[10.7.1, 10.8.0)` |
| `Doka.EntityFrameworkCore.Graph.MySql` | `MySqlConnector` | `[3.0.0, 4.0.0)` |
| `Doka.EntityFrameworkCore.Graph.Postgres` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.Postgres` | `Npgsql.EntityFrameworkCore.PostgreSQL` | `[10.0.4, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | `Microsoft.EntityFrameworkCore.Sqlite` | `[10.0.16, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | `Doka.EntityFrameworkCore.Graph` | exactly the version of the same release |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | `Microsoft.EntityFrameworkCore.SqlServer` | `[10.0.16, 11.0.0)` |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | `System.Security.Cryptography.Pkcs` | `[10.0.16, 11.0.0)` |

Each upper bound is exclusive, so no stable package of the next framework major
or provider line satisfies a range.

## Framework release lines

| Line | Branch | Framework | Versions | Status |
| --- | --- | --- | --- | --- |
| main | `main` | .NET 10, EF Core 10 (generally available) | `10.x`, stable and pre-release | active |

There is no line for .NET 11 yet; the [roadmap](../ROADMAP.md) names it.

## Platform matrix

| Component | Supported | Tested in CI |
| --- | --- | --- |
| .NET 10 | yes | yes, SDK 10.0.405 |
| Operating systems that .NET 10 supports | yes | Linux on x64 (`ubuntu-26.04`) |
| MariaDB 10.11, 11.4, 11.8 and 12.3 (`Doka.EntityFrameworkCore.MySql` 10.7.1) | yes, primary | yes, each engine |
| MySQL 8.4 and 9.7 (`Doka.EntityFrameworkCore.MySql` 10.7.1); multiple cascading paths from one parent to an edge on MySQL 9.6+ need adjacency guards or native InnoDB keys ([D-049](decisions/D-049-integrated-adjacency-reads-and-host-writes.md#mysql-foreign-key-handling)) | yes | yes, each engine |
| PostgreSQL 15, 16, 17, 18 and 19 (`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4) | yes | yes, each engine |
| SQLite 3.46.1 or later, file and in-memory (`Microsoft.EntityFrameworkCore.Sqlite` 10.0.16) | yes | yes, both forms |
| SQL Server 2019, 2022 and 2025 (`Microsoft.EntityFrameworkCore.SqlServer` 10.0.16) | secondary, with the routes that [D-015](decisions/D-015-secondary-sql-server-investment.md) qualifies | yes, each engine and compatibility level of `ProviderTarget` |
| `Doka.EntityFrameworkCore.NestedSet.MySql` 10.4.1 in the same model | yes | yes, both registration orders on each MySQL and MariaDB engine |
| `Doka.EntityFrameworkCore.SafeMigrations` 10.8.0 adapters | optional, with the [guarded journal integration](guides/migrations.md#guarded-journal-integration) on MariaDB and MySQL | yes, on MariaDB 12.3, PostgreSQL 18 and both SQLite forms |
| Trimming and native AOT | not qualified | no |

The exact images of the database engines are pinned in
`docker/compose.yml`. Package version compatibility alone
establishes no support for an engine, operation or mapping; support means the
operation, mapping and options combinations the tests below execute.

The [optional change journal](performance/scalability.md#journal-provider-support)
has a narrower support matrix of its own, and the
[physical key types](guides/provider-setup.md#physical-keys-on-mysql-and-mariadb)
of protected writes are listed for MySQL and MariaDB.

## Maintenance

Only the latest release receives fixes.

## Test ownership

| Area | Test project | Runs in |
| --- | --- | --- |
| Graph semantics and algorithms without EF Core | `tests/Doka.Graph.Tests` | CI, one job |
| Shared EF Core mapping, queries, mutations and maintenance | `tests/Doka.EntityFrameworkCore.Graph.Tests` | CI, one job on SQLite, MySQL, PostgreSQL and SQL Server model metadata without a server |
| Native MySQL and MariaDB routes, layout comparisons | `tests/Doka.EntityFrameworkCore.Graph.MySql.Tests` | CI, in the job of each MariaDB and MySQL engine through `DOKA_GRAPH_TEST_TARGET` |
| PostgreSQL, SQLite and SQL Server routes, layout and reference/candidate comparisons | `tests/Doka.EntityFrameworkCore.Graph.Providers.Tests` | CI, one job per PostgreSQL version, SQLite form and SQL Server release through `DOKA_GRAPH_PROVIDER_TARGET` |
| Public API as consumers use it | `tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests` | CI, in the job of each MariaDB and MySQL engine |
| NestedSet in the same model | `tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests` | CI, in the job of each MariaDB and MySQL engine |
| Generated EF Core migration chains | `tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests` | CI, one job on the default `DOKA_GRAPH_MIGRATION_TARGET` selection |
| SafeMigrations composition | `tests/Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests` | CI, one job on the default `DOKA_GRAPH_MIGRATION_TARGET` selection |
| Guarded change journal on MariaDB and MySQL | `tests/Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests` | CI, in the SafeMigrations job on the default `DOKA_GRAPH_MIGRATION_TARGET` selection |
| Large native graphs (stress) | `tests/Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests`, `tests/Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests` | `tests-stress.yml`, one job per MariaDB and MySQL engine and per PostgreSQL version, on release candidates or manual request |
| Benchmark profiles | `tests/Doka.EntityFrameworkCore.Graph.Benchmarks.Tests` | CI, one job, without Docker |
| Container startup of fixtures, samples and benchmark databases; BenchmarkDotNet Dry jobs | `tests/Doka.EntityFrameworkCore.Graph.Tooling.Tests` | Every pull request that changes more than documentation, scheduled and manual CI, and release candidates |

The package metadata and layout are checked by `doka-labs/workflows` against
`release.metadata` and `release.packageRules` of `.github/release-policy.json`,
in pull requests and on the packed candidate.

Without a selection, the MySQL, consumer and coexistence suites use MariaDB
12.3; the portable suite uses both SQLite forms and PostgreSQL 15 to 19; the
migration suites use the native default, both SQLite forms and PostgreSQL 18.

| Variable | Values |
| --- | --- |
| `DOKA_GRAPH_TEST_TARGET` | `mariadb1011`, `mariadb114`, `mariadb118`, `mariadb123`, `mysql84`, `mysql97`, `all-mariadb`, `all-mysql`, `all` |
| `DOKA_GRAPH_PROVIDER_TARGET` | `sqlite`, `sqlite-memory`, `postgres15`, `postgres16`, `postgres17`, `postgres18`, `postgres19`, `all` (the seven primary targets), `sqlserver`, comma-separated |
| `DOKA_GRAPH_MIGRATION_TARGET` | the aliases of both variables above, comma-separated; `all` excludes SQL Server |

## Required behavioral coverage

Tests cover every public operation family on every primary engine of the
platform matrix: mapping and identity, direct neighbors, reachability, paths,
exact costs, validity and recurrence, journeys, single and bulk mutations,
atomic groups and net effects, Host saves, node and instance lifecycle,
validation, write-paused and online rebuilding, node indexes, budgets, errors
and diagnostics. Each family is checked against an independent expectation,
including failure, cancellation, rollback and cleanup paths.

`.github/coverage-policy.json` sets the thresholds that the coverage gate of
every pull request enforces:

| Assembly | Minimum line coverage | Minimum branch coverage |
| --- | --- | --- |
| `Doka.Graph` | 95 % | 88 % |
| `Doka.EntityFrameworkCore.Graph` | 90 % | 76 % |
| `Doka.EntityFrameworkCore.Graph.MySql` | 91 % | 77 % |
| `Doka.EntityFrameworkCore.Graph.Postgres` | 97 % | 85 % |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | 97 % | 83 % |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | 80 % | 61 % |

The classes that protect, change and check stored graphs have floors of their
own, so that a large assembly cannot hide a loss in one of them. A class
includes its async methods and iterators:

| Class | Minimum line coverage | Minimum branch coverage |
| --- | --- | --- |
| `` GraphJourneySearch`3 `` | 93 % | 90 % |
| `GraphTimePolicy` | 98 % | 98 % |
| `` GraphTraversal`3 `` | 96 % | 84 % |
| `GraphWindowSet` | 98 % | 96 % |
| `GraphModelValidator` | 87 % | 76 % |
| `GraphPrivateProofSchema` | 87 % | 72 % |
| `GraphRelationalDbMutationStore` | 78 % | 69 % |
| `GraphRelationalHostSaveCoordinator` | 91 % | 75 % |
| `GraphRelationalMutationBoundaryRunner` | 93 % | 88 % |
| `GraphRelationalMutationExecutor` | 89 % | 71 % |
| `` GraphRelationalSetProducer`3 `` | 94 % | 90 % |
| `GraphSaveCommandsInterception` | 98 % | 79 % |
| `GraphHostProofCommandBatchPreparer` | 98 % | 93 % |
| `GraphHostProofSaveAdmissionInterceptor` | 98 % | 81 % |
| `GraphHostProofScopeState` | 91 % | 67 % |
| `` GraphRelationalMutationDelta`3 `` | 97 % | 85 % |
| `MySqlGraphAdjacencyStore` | 95 % | 87 % |
| `MySqlGraphEdgeWriter` | 90 % | 69 % |
| `MySqlGraphHostProofStore` | 90 % | 67 % |
| `MySqlGraphJournalLease` | 95 % | 72 % |
| `MySqlGraphJournalWalk` | 98 % | 86 % |
| `MySqlGraphMutationScope` | 92 % | 82 % |
| `MySqlGraphNativeProtectionRead` | 90 % | 69 % |
| `MySqlGraphSetTable` | 93 % | 78 % |
| `MySqlGraphWriteProtection` | 91 % | 77 % |
| `` MySqlGraphDirectEffects`3 `` | 92 % | 79 % |
| `PostgresGraphMutationDialect` | 97 % | 92 % |
| `PostgresGraphReadPlatform/Session` | 92 % | 79 % |
| `SqliteGraphMutationDialect` | 98 % | 81 % |
| `SqliteGraphReadPlatform/Session` | 95 % | 78 % |
| `SqlServerGraphMutationDialect` | 93 % | 59 % |
| `SqlServerGraphReadPlatform/Session` | 88 % | 67 % |

## Performance evidence

`benchmarks/Doka.EntityFrameworkCore.Graph.Benchmarks` measures the documented
workloads ([benchmarks](../benchmarks/README.md)); the reports are in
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

- The CI runs on Linux on x64; Windows and macOS are not exercised in CI.
- The database tests cover the engine versions of the platform matrix, not
  other patch versions or cloud variants of the engines.
- Local Run All excludes explicit workloads. CI includes them in every
  selected project. The provider stress cases run on PostgreSQL only.
  See [test groups](../tests/README.md#test-groups).
- Coverage shows which lines ran, not that every result was checked.
- The benchmarks show the cost on one machine, not on the machine of an
  application.

## Adding or updating support

1. Change the version in `Directory.Packages.props`, or the image tag and
   index digest in `docker/compose.yml`.
2. For a new database engine, add its service to
   `docker/compose.yml` and its name to the fixture resolver of
   the affected test projects.
3. Restore with `dotnet restore Doka.EntityFrameworkCore.Graph.slnx` to update
   the lock files, and run the tests of the affected projects on the engine.
4. Update the platform matrix of this document and, for a change of the
   dependencies of a package, the product baseline.
