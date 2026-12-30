# Contributing

General contribution rules are in the [Doka Labs contributing guide](https://github.com/doka-labs/.github/blob/main/CONTRIBUTING.md).
This file adds what applies to Doka.EntityFrameworkCore.Graph only.

## Prerequisites

- The .NET SDK that `global.json` pins (10.0.405, without roll-forward).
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
`docker/compose.yml`, selected with `DOKA_GRAPH_TEST_TARGET`:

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
coverage, the test groups (ordinary, stress and tooling), timeouts and the
owned database servers.

## Required engineering gates

The required check `required / Required` judges these jobs of
`.github/workflows/ci.yml`; `dependency-review / Review` is required as well.
Both start once a pull request is ready for review: a draft runs neither, and
marking it ready starts them without a push. The commands reproduce the jobs
locally from the repository root.

| Gate | Local command |
| --- | --- |
| Code style | `dotnet format Doka.EntityFrameworkCore.Graph.slnx style --severity warn --verify-no-changes --no-restore` and `dotnet format Doka.EntityFrameworkCore.Graph.slnx style --diagnostics IDE0005 --severity hidden --verify-no-changes --no-restore` |
| Tests | the commands under [Tests](#tests), one per project, engine and provider target, as the `.github/workflows/tests-*.yml` workflows list them |
| Coverage | run every test command with `--results-directory coverage -- --coverlet`, then from a checkout of `doka-labs/workflows`: `python3 -I tools/coverage/coverage.py --reports /path/to/Doka.EntityFrameworkCore.Graph/coverage --policy /path/to/Doka.EntityFrameworkCore.Graph/.github/coverage-policy.json --release-policy /path/to/Doka.EntityFrameworkCore.Graph/.github/release-policy.json` |
| Decision records | `docker run --rm --network none --volume "${PWD}:/work:ro" ghcr.io/kdominic89/madr-check@sha256:9a43142724a448422d145a1695ff6adbbb7a9fab665a70c2c62b37ed727ab854 validate --profile doka docs/decisions` |
| Architecture document | after the restore under [Build](#build): `docker run --rm --network none --volume "${PWD}:${PWD}:ro" --volume "${HOME}/.nuget/packages:${HOME}/.nuget/packages:ro" --workdir "${PWD}" ghcr.io/kdominic89/as-built-dotnet@sha256:88bbc7c38b970c9100a648435a6a383044885f0ea81ebef22d3cf98736e99ffd check docs/architecture.md`; with `write` instead of `check` and a writable mount of the checkout, it updates the blocks it owns |
| Release policy | from a checkout of `doka-labs/workflows` next to this one: `python3 -E -s -m tools.release_lines check --root ../Doka.EntityFrameworkCore.Graph --line refs/heads/main` |
| Workflow lint | `actionlint` and `zizmor --offline --persona=regular .github/workflows` |
| Pack and package check | `dotnet pack src/<package>/<package>.csproj --configuration Release` for each of the six packable projects under `src/`; the package check itself runs only in CI |

A pull request also runs the tooling tests unless it changes only
documentation; the stress tests run with `.github/workflows/tests-stress.yml`.
[The test documentation](tests/README.md#test-groups) describes both groups.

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
- A change of the code that changes a block `as-built` owns in
  `docs/architecture.md` updates the document with `as-built write` in the same
  pull request.
- A decision about a contract is recorded under `docs/decisions/` before the
  code that implements it.
