# Samples

## Prerequisites

- The .NET SDK that `global.json` pins.
- Docker. Each sample starts its own MariaDB 12.3 container with
  Testcontainers, from the digest-pinned entry of
  `docker/compose.yml`, and removes it at the end. The first
  run may download the image.
- Or an existing server: set `DOKA_GRAPH_SAMPLE_CONNECTION` to a MySqlConnector
  connection string of a supported MariaDB server and an account that may
  create and drop databases; Docker is then not needed. The sample ignores the
  database name of the string, creates a new `doka_graph_sample_<random>`
  database with `utf8mb4_unicode_ci` and removes only that database on exit.

Each sample is a .NET 10 console program with its own `Program.cs`. It creates
its schema with `EnsureCreatedAsync`, seeds a small graph, calls the public API,
prints the actual results and exits; connection strings and generated passwords
are not printed. Ctrl+C cancels startup or demonstration work, cleanup runs to
the end without that token, and a failure ends the program with a nonzero exit
code; a forcibly killed process cannot clean up, so its database on an existing
server then remains. `-- --help` shows the usage without starting a database.
Services borrow the Host context and transaction; [Shared](Shared) owns only the
console and database lifetime.

## Example catalog

| Sample | Shows | Needs | Run |
| --- | --- | --- | --- |
| [`Doka.Graph.FamilyTree.Consumer`](Doka.Graph.FamilyTree.Consumer/README.md) | shared ancestors, distinct descendants, an isolated person, relation removal and rollback; prints three ancestors and three descendants, and a parent count that changes from two to one and returns to two after rollback | Docker | `dotnet run --project samples/Doka.Graph.FamilyTree.Consumer` |
| [`Doka.Graph.Scim.Consumer`](Doka.Graph.Scim.Consumer/README.md) | direct and inherited groups, an alternative path, a representation journal and rollback, written by Graph and as a tracked save under a write-set guard; Engineering stays inherited after Team A is removed | Docker | `dotnet run --project samples/Doka.Graph.Scim.Consumer` |
| [`Doka.Graph.Routing.Consumer`](Doka.Graph.Routing.Consumer/README.md) | exact decimal fares, earliest arrival, a temporal closure and a fare mutation; prints fare 0.30 and arrival 08:04 UTC, then 0.40 and 08:10 after the closure, and 0.25 after the update | Docker | `dotnet run --project samples/Doka.Graph.Routing.Consumer` |
| [`Doka.Graph.Indexes.Consumer`](Doka.Graph.Indexes.Consumer/README.md) | spatial and ordered queries with process and database storage, fixed and live views and rollback | Docker | `dotnet run --project samples/Doka.Graph.Indexes.Consumer` |
