# Run the Graph samples

All four projects are .NET 10 console applications with their own `Program.cs`.
In Rider, select any sample project and choose **Run**. From the repository root:

```sh
dotnet run --project samples/Doka.Graph.FamilyTree.Consumer
dotnet run --project samples/Doka.Graph.Scim.Consumer
dotnet run --project samples/Doka.Graph.Routing.Consumer
dotnet run --project samples/Doka.Graph.Indexes.Consumer
```

Prerequisites: the .NET SDK selected by `global.json` and a running Docker-compatible
engine. Testcontainers starts one private MariaDB 12.3.3 container per invocation,
using the same digest-pinned catalog entry as native qualification. Dependency
updates retain the .NET 10 SDK and provider line; the selected exact versions
are owned by central package management. The first run may download
the image. No manually created database, credentials or migration command is needed.
Rider and `dotnet run` use the same executable entry points.

Each program creates its schema, seeds a small graph, performs public API calls,
prints the actual results and exits. It removes its container and database when
finished. Repeated or concurrent runs have independent data and random local ports.
Connection strings and generated passwords are not printed.

| Sample | Demonstration | Expected observations |
| --- | --- | --- |
| [Family tree](Doka.Graph.FamilyTree.Consumer/README.md) | Shared ancestors, distinct descendants, isolated person, relation removal and rollback | Three ancestors, three descendants, zero isolated ancestors; parent count changes from two to one and returns to two after rollback |
| [SCIM membership](Doka.Graph.Scim.Consumer/README.md) | Direct/inherited groups, alternative path, representation journal and rollback | Engineering remains inherited after removing Team A; rollback restores both direct groups and removes the journal changes |
| [Routing](Doka.Graph.Routing.Consumer/README.md) | Exact decimal fares, earliest arrival, temporal closure and fare mutation | Initial fare 0.30 and arrival 08:04 UTC; closure selects fare 0.40 and arrival 08:10; explicit fare update produces 0.25 |
| [Node indexes](Doka.Graph.Indexes.Consumer/README.md) | Spatial and ordered queries with process/database storage, fixed/live views and rollback | Fixed results retain their captured values; live results follow coordinated changes and return after rollback |

## Use an existing server

Optionally set `DOKA_GRAPH_SAMPLE_CONNECTION` to a valid MySqlConnector connection
string before running a project. Use a supported MariaDB server, preferably the
default MariaDB 12.3 line, and an account allowed to create and drop databases.
Keep credentials in your local environment or Rider run configuration.

The program detects the server version. It ignores the supplied database name and
creates a new `doka_graph_sample_<random>` database with `utf8mb4_unicode_ci`.
Only that successfully created database is removed on exit. Existing databases
are neither migrated, seeded nor deleted. External mode does not require Docker.

## Cancellation and failures

Press Ctrl+C to cancel startup or demonstration work. Cleanup deliberately finishes
without that cancellation token. Sample database commands have no implicit time
limit; failure remains visible as a nonzero exit code. A forcibly killed process
cannot run its cleanup; Testcontainers also enables its resource reaper for owned
containers. External databases from a forcibly killed run may need manual removal.

Append `-- --help` to any command to show usage without starting a database.
Unknown arguments fail before database startup.

Schema creation with `EnsureCreatedAsync` is intentional for these disposable
demonstrations. Production applications own their normal EF migration workflow.
Services continue to borrow their Host context and transaction; executable startup
in [Shared](Shared) owns only console and database lifetime. The family mapping
remains provider-neutral, while its demonstration selects the MariaDB adapter.
