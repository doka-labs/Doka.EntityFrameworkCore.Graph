# Doka.Graph

Doka.Graph adds typed graph operations to existing Entity Framework Core models.
Host entities keep their mappings, keys, converters and unit of work. A separate
`GraphAccess` type identifies each graph definition; `InGraph(...)` selects its
instance. Entities do not inherit from the graph access type, and ID value
objects are optional.

Directed, undirected and mixed graphs support direct neighbors, reachability,
paths, relational projections, paging and explicit atomic mutations. Optional
layers add exact `long`/`decimal` costs, UTC validity, calendar recurrence and
time-dependent journeys. Structural operations do not initialize those layers.

Optional [node indexes](docs/guides/node-indexes.md) add exact Cartesian k-d search and
ordered lookup over graph references. Storage and fixed/synchronous visibility
are explicit. The [runnable index consumer](samples/Doka.Graph.Indexes.Consumer/README.md)
demonstrates activation, changes, captured readers, and Host rollback.

Graph targets .NET 10 and EF Core 10. [Support and qualification](docs/support-and-qualification.md)
lists the supported engines and the tests behind them, and the
[qualification ledger](docs/evidence/coverage.md) records executed scopes. Passing tests do not
establish an efficient deployment footprint or arbitrary provider parity.

Every controlled operation requires an explicit `CancellationToken`. Forward the
request or work-scope token; use `CancellationToken.None` deliberately when the
caller has no cancelable lifetime. Cancellation does not install a hidden
operation timeout. [D-067](docs/decisions/D-067-targeted-public-api-analysis-exceptions.md)
records this API contract and the two retained cost-selector naming exceptions.

## Choose the integration

| Project | Responsibility |
| --- | --- |
| `Doka.Graph` | EF-free graph identities, rules, values and algorithms. |
| `Doka.EntityFrameworkCore.Graph` | EF mapping, typed access and shared operation contracts. |
| `Doka.EntityFrameworkCore.Graph.MySql` | One Doka adapter for both MariaDB and MySQL. |
| `Doka.EntityFrameworkCore.Graph.Postgres` | PostgreSQL integration. |
| `Doka.EntityFrameworkCore.Graph.Sqlite` | SQLite integration. |
| `Doka.EntityFrameworkCore.Graph.SqlServer` | Secondary SQL Server integration. Native x64 qualification remains open. |

Reference the matching adapter and register Graph on its native provider builder:

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseMySql(connectionString, serverVersion, provider => provider.UseGraphs())
    .Options;
```

`serverVersion` is the Host's configured Doka server version. PostgreSQL uses
`UseNpgsql(..., provider => provider.UseGraphs())`; SQLite uses
`UseSqlite(..., provider => provider.UseGraphs())`. The
[provider quickstart](docs/guides/provider-setup.md) contains the exact transaction,
retry, permission and locking requirements for each adapter.

## Map a graph and use it

The executable [family-tree example](samples/Doka.Graph.FamilyTree.Consumer/README.md)
maps ordinary `Family`, `Person` and `Parentage` entities. Its
[EF mapping](samples/Doka.Graph.FamilyTree.Consumer/FamilyTreeContext.cs)
assigns the family instance, node key and parent-to-child endpoints. Several
parents can reach the same child without duplicating the person.

With that model and existing people, use the typed access type:

```csharp
await using var context = new FamilyTreeContext(options);
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.RepeatableRead, cancellationToken);

var graph = context.Graph<FamilyTreeGraph>().InGraph(familyId).Structural();
await graph.Mutations().AddEdgeAsync(parentId, childId, cancellationToken);
var descendants = await graph.ReachableFrom(parentId).ToListAsync(cancellationToken);

await transaction.CommitAsync(cancellationToken);
```

This transaction is the MariaDB/MySQL form. Use `Serializable` for a unit that
writes through PostgreSQL, SQLite or SQL Server; copying the MariaDB isolation
unchanged to those adapters is not supported. Graph borrows the Host's transaction
and does not create a retry loop or commit it.

Graph mutations execute their database work explicitly. Ordinary tracked Host
changes are saved separately through `SaveGraphHostChangesAsync` when they affect
configured graph sources, proofs or adjacency. Graph does not automatically call
`SaveChanges` or refresh tracked entities after native writes or rollback.

Use ordinary EF migrations for Graph's declared indexes and optional private
storage. When integrating over existing data, initialize configured private
proofs and explicitly rebuild derived storage through `Maintenance()`. Normal
operations can use temporary database workspaces; the
[permission contract](docs/guides/provider-setup.md#temporary-workspaces-and-permissions)
is separate from migration ownership.

See [schema migrations](docs/guides/migrations.md) for snapshot and schema ownership,
complete migration-chain qualification, and optional SafeMigrations composition.

## Examples and operational guides

All four samples have a `Program.cs` and run directly from Rider or the CLI.
With .NET 10 and Docker running, for example:

```sh
dotnet run --project samples/Doka.Graph.Scim.Consumer
```

Each run starts its own MariaDB 12.3, seeds a graph, prints actual results and
cleans up. See [sample execution](samples/README.md) for all commands and external
server options.

- [SCIM membership](samples/Doka.Graph.Scim.Consumer/README.md): direct and
  transitive groups, exact net effects, coordinated Host revisions and rollback.
- [Family ancestry](samples/Doka.Graph.FamilyTree.Consumer/README.md): ordinary
  entities, native `Guid` keys, shared descendants and public queries/mutations.
- [Optional k-d and ordered indexes](samples/Doka.Graph.Indexes.Consumer/README.md):
  both storage forms, fixed/live views, coordinated changes and rollback.
- [Costs, validity and journeys](samples/Doka.Graph.Routing.Consumer/README.md).
- [Provider setup and transaction requirements](docs/guides/provider-setup.md).
- [Online rebuild and recovery](docs/guides/online-rebuild.md).
- [ActivitySource and Meter diagnostics](docs/guides/diagnostics.md).
- [Errors and failure information](docs/guides/errors.md) and
  [limitations](docs/limitations.md).
- [Architecture](docs/architecture.md), [support and qualification](docs/support-and-qualification.md)
  and [executed evidence](docs/evidence/coverage.md).
- [Documentation overview](docs/README.md) and
  [MADR decision records](docs/decisions/README.md).

<a id="host-physical-mappings"></a>
The Host preserves physical mappings, session routing and transaction ownership
through an operation, including preventing same-name temporary table shadows.
[D-046](docs/decisions/D-046-host-physical-mapping-stability.md) records the
MariaDB 10.11 catalog boundary without imposing additional SHOW privileges.

## Build and tests

Use the SDK pinned by [global.json](global.json):

```sh
dotnet build Doka.EntityFrameworkCore.Graph.slnx --configuration Release
dotnet test Doka.EntityFrameworkCore.Graph.slnx --configuration Release
```

Native tests use xUnit v3 and Testcontainers. Docker is required for server
profiles. Local/Rider runsettings select MariaDB 12.3 by default; the portable
suite selects SQLite and PostgreSQL. Each test owns its database, while cases
share one lazily started server per selected engine and run in parallel. The
complete native MySQL/MariaDB matrix uses parallel engine-selected runner
processes to isolate EF's process-wide automatic service cache.

The ordinary run excludes explicitly selected load tests, implementation
comparisons and experimental studies. They remain available through the `Lane`
trait and xUnit's explicit-test selection. See [test execution](tests/README.md)
for complete matrix commands, lane selection, cancellation and timeout ownership.
The [image manifest](docker/database-images.Dockerfile) pins server images.

A default-target result does not qualify another profile. The selected
[Connector transport contract](tests/README.md#known-external-transport-failures)
requires exact-byte GUID success on prepared and unprepared commands with
MySqlConnector 3.0.0. Doka 10.7.0 retains the earlier fixed-binary byte-array
mapping repair; host/proof and Graph integration controls require successful reads.
Historical counts and current repair results belong in the
[coverage ledger](docs/evidence/coverage.md), rather than this introduction.

Performance and memory efficiency are design and acceptance requirements.
Measurements include native commands, transport, indexes, retained state and
maintenance. Elapsed time, throughput, allocations and RAM are diagnostic;
there are no hardware- or load-dependent performance pass/fail thresholds.
