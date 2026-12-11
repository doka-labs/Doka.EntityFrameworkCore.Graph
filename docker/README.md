# Database images

## Images

`database-images.Dockerfile` pins every image by tag and digest; the MariaDB,
MySQL and PostgreSQL stages use the multi-platform index digest, and SQL Server
keeps its amd64-only manifests.

| Stage | Image | Used by |
| --- | --- | --- |
| `mariadb1011` | `mariadb:10.11.20` | MySQL, consumer, coexistence and migration tests, `compose.yml` |
| `mariadb114` | `mariadb:11.4.14` | the same |
| `mariadb118` | `mariadb:11.8.10` | the same |
| `mariadb123` | `mariadb:12.3.4` | the same, samples |
| `mysql84` | `mysql:8.4.13` | MySQL, consumer, coexistence and migration tests, `compose.yml` |
| `mysql97` | `mysql:9.7.4` | the same |
| `postgres15` | `postgres:15.20-bookworm` | provider and migration tests, `compose.yml` |
| `postgres16` | `postgres:16.16-bookworm` | the same |
| `postgres17` | `postgres:17.12-bookworm` | the same |
| `postgres18` | `postgres:18.7-bookworm` | the same |
| `postgres19` | `postgres:19.0-bookworm` | the same |
| `sqlserver2019` | `mcr.microsoft.com/mssql/server:2019-CU32-GDR13-ubuntu-20.04` | provider and migration tests on an x64 host |
| `sqlserver2022` | `mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04` | the same |
| `sqlserver2025` | `mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04` | the same |

## How tests use the images

The database tests, samples and benchmarks embed `database-images.Dockerfile`
as a resource and read the `FROM` line of their stage; the
[test documentation](../tests/README.md) names the variables that select a
stage, and the benchmarks select their engines the same way. Testcontainers starts the servers from the pinned images and removes
them when the run ends, so no server outlives a run.

## Update an image

Change the tag and the digest of the stage in the same commit as the test
changes the new version needs. The current index digest of a tag:

```sh
docker buildx imagetools inspect mariadb:12.3.4 --format '{{json .Manifest.Digest}}'
```

Expected: the digest of the multi-platform index in quotes, `"sha256:..."`;
without the quotes it is the value after `@` in the `FROM` line.

## Run a database locally

`compose.yml` has one profile per MariaDB, MySQL and PostgreSQL stage. Start a
server and wait until it is healthy:

```sh
docker compose -f docker/compose.yml --profile mariadb123 up -d --wait
```

Expected: `Container doka-graph-mariadb123-1 Healthy`. Run a sample against
it:

```sh
DOKA_GRAPH_SAMPLE_CONNECTION="Server=127.0.0.1;Port=35023;User ID=root;Password=graph-local-root" dotnet run --project samples/Doka.Graph.FamilyTree.Consumer
```

The sample creates its own `doka_graph_sample_<random>` database on the server
and removes it on exit; the [samples](../samples/README.md) describe this
mode. The samples connect to the MariaDB and MySQL stages only.

## Connect from an IDE

| Stage | Host and port | Database | User | Password |
| --- | --- | --- | --- | --- |
| `mariadb1011` | `127.0.0.1:35011` | `graph` | `graph` | `graph-local` |
| `mariadb114` | `127.0.0.1:35014` | `graph` | `graph` | `graph-local` |
| `mariadb118` | `127.0.0.1:35018` | `graph` | `graph` | `graph-local` |
| `mariadb123` | `127.0.0.1:35023` | `graph` | `graph` | `graph-local` |
| `mysql84` | `127.0.0.1:35084` | `graph` | `graph` | `graph-local` |
| `mysql97` | `127.0.0.1:35097` | `graph` | `graph` | `graph-local` |
| `postgres15` | `127.0.0.1:55415` | `graph` | `graph` | `graph-local` |
| `postgres16` | `127.0.0.1:55416` | `graph` | `graph` | `graph-local` |
| `postgres17` | `127.0.0.1:55417` | `graph` | `graph` | `graph-local` |
| `postgres18` | `127.0.0.1:55418` | `graph` | `graph` | `graph-local` |
| `postgres19` | `127.0.0.1:55419` | `graph` | `graph` | `graph-local` |

The MariaDB and MySQL servers accept the user `root` with the password
`graph-local-root`, which the samples need to create their databases. These
are local defaults: `GRAPH_DEV_DATABASE`, `GRAPH_DEV_USER`,
`GRAPH_DEV_PASSWORD`, `GRAPH_DEV_ROOT_PASSWORD` and one port variable per
stage, the stage name in capitals, for example `GRAPH_DEV_MARIADB123_PORT`,
override them.

## Stop and clean up

```sh
docker compose -f docker/compose.yml --profile mariadb123 down
```

stops the server and keeps its data. This command deletes the data as well:

```sh
docker compose -f docker/compose.yml --profile mariadb123 down --volumes
```
