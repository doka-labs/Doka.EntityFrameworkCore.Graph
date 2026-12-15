# Database images

## Images

`compose.yml` pins the image of every service by tag and digest; no other file
of the repository holds an image reference. The MariaDB, MySQL and PostgreSQL
services use the multi-platform index digest, and SQL Server keeps its
amd64-only manifests.

| Service | Engine line | Used by |
| --- | --- | --- |
| `mariadb1011` | MariaDB 10.11 | MySQL, consumer, coexistence and migration tests |
| `mariadb114` | MariaDB 11.4 | the same |
| `mariadb118` | MariaDB 11.8 | the same |
| `mariadb123` | MariaDB 12.3 | the same, samples |
| `mysql84` | MySQL 8.4 | MySQL, consumer, coexistence and migration tests |
| `mysql97` | MySQL 9.7 | the same |
| `postgres15` | PostgreSQL 15 | provider and migration tests |
| `postgres16` | PostgreSQL 16 | the same |
| `postgres17` | PostgreSQL 17 | the same |
| `postgres18` | PostgreSQL 18 | the same |
| `postgres19` | PostgreSQL 19 | the same |
| `sqlserver2019` | SQL Server 2019 | provider and migration tests on an x64 host |
| `sqlserver2022` | SQL Server 2022 | the same |
| `sqlserver2025` | SQL Server 2025 | the same |

## How tests use the images

The database tests, samples and benchmarks embed `compose.yml` as a resource
and read the `image:` of their service; the
[test documentation](../tests/README.md) names the variables that select a
service, and the benchmarks select their engines the same way. Testcontainers
starts the servers from the pinned images and removes them when the run ends,
so no server outlives a run.

## Update an image

Change the tag and the digest of the service in the same commit as the test
changes the new version needs; Dependabot proposes new digests within an engine
line monthly. The current index digest of a tag, with `<image>:<tag>` taken
from the `image:` line of the service up to the `@`:

```sh
docker buildx imagetools inspect <image>:<tag> --format '{{json .Manifest.Digest}}'
```

Expected: the digest of the multi-platform index in quotes, `"sha256:..."`;
without the quotes it is the value after `@` in the `image:` line.

## Run a database locally

Start one server by its service name and wait until it is healthy:

```sh
docker compose -f docker/compose.yml up -d --wait mariadb123
```

Expected: `Container doka-graph-mariadb123-1 Healthy`. Run a sample against
it:

```sh
DOKA_GRAPH_SAMPLE_CONNECTION="Server=127.0.0.1;Port=35023;User ID=root;Password=graph-local-root" dotnet run --project samples/Doka.Graph.FamilyTree.Consumer
```

The sample creates its own `doka_graph_sample_<random>` database on the server
and removes it on exit; the [samples](../samples/README.md) describe this
mode. The samples connect to the MariaDB and MySQL services only.

## Connect from an IDE

| Service | Host and port | Database | User | Password |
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
| `sqlserver2019` | `127.0.0.1:53419` | `master` | `sa` | `Graph-local-1` |
| `sqlserver2022` | `127.0.0.1:53422` | `master` | `sa` | `Graph-local-1` |
| `sqlserver2025` | `127.0.0.1:53425` | `master` | `sa` | `Graph-local-1` |

The MariaDB and MySQL servers accept the user `root` with the password
`graph-local-root`, which the samples need to create their databases. These
are local defaults: `GRAPH_DEV_DATABASE`, `GRAPH_DEV_USER`,
`GRAPH_DEV_PASSWORD`, `GRAPH_DEV_ROOT_PASSWORD`,
`GRAPH_DEV_SQLSERVER_PASSWORD` and one port variable per service, the service
name in capitals, for example `GRAPH_DEV_MARIADB123_PORT`, override them. The
SQL Server services run on x64 hosts only.

## Stop and clean up

```sh
docker compose -f docker/compose.yml down
```

stops the servers and keeps their data. This command deletes the data of all
services as well:

```sh
docker compose -f docker/compose.yml down --volumes
```
