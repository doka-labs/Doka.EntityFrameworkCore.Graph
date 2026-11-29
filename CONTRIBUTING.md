# Contributing

General contribution rules are in the [Doka Labs contributing guide](https://github.com/doka-labs/.github/blob/main/CONTRIBUTING.md).
This file adds what applies to Doka.EntityFrameworkCore.Graph only.

## Prerequisites

- The .NET SDK that `global.json` pins (10.0.404, without roll-forward).
- Docker, for the database tests, the samples and the benchmarks.
  Testcontainers starts and removes the servers itself. Native SQL Server runs
  need an x64 container host.

## Build

```sh
dotnet restore Doka.EntityFrameworkCore.Graph.slnx --locked-mode
dotnet build Doka.EntityFrameworkCore.Graph.slnx --configuration Release --no-restore
```

The build treats warnings as errors and ends with `0 Warning(s)` and
`0 Error(s)`.

## Tests

Each test project runs in its own process:

```sh
dotnet test --project tests/Doka.Graph.Tests --configuration Release --no-build
```

The native MySQL and MariaDB tests run once per engine of
`docker/database-images.Dockerfile`, selected with `DOKA_GRAPH_TEST_TARGET`:

```sh
DOKA_GRAPH_TEST_TARGET=mysql84 dotnet test --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests --configuration Release --no-build
```

The portable providers run together, and the migration suites take their own
selection:

```sh
DOKA_GRAPH_PROVIDER_TARGET=all dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Providers.Tests --configuration Release --no-build
DOKA_GRAPH_MIGRATION_TARGET=all dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Migrations.Tests --configuration Release --no-build
```

The [test ownership](docs/support-and-qualification.md#test-ownership) lists
every project and its selection, and the
[local verification levels](docs/support-and-qualification.md#local-verification-levels)
list the commands from a quick check to the full run. The
[test documentation](tests/README.md) describes the parallel six-engine run,
coverage, the explicit load, comparison and study lanes, timeouts and the
owned database servers.

## Product rules

- The projects under `src/` take no dependency beyond the ones in the
  [product baseline](docs/support-and-qualification.md#product-baseline).
- `Doka.Graph` stays free of EF Core; EF Core types appear only in
  `Doka.EntityFrameworkCore.Graph` and the provider packages
  ([D-014](docs/decisions/D-014-framework-and-ef-core-baseline.md)).
- A change of the public API updates `PublicAPI.Unshipped.txt` of its project
  in the same pull request.
- A new error code is added to `GraphErrorCode` with its `<summary>` and
  documented in the [error guide](docs/guides/errors.md).
- A decision about a contract is recorded under `docs/decisions/` before the
  code that implements it.
