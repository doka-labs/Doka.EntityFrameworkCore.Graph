# Public node-index consumer

With .NET 10 and Docker running, choose this project in Rider and click **Run**, or:

```sh
dotnet run --project samples/Doka.Graph.Indexes.Consumer
```

[Program.cs](Program.cs) uses the shared executable-sample infrastructure to start
an isolated MariaDB 12.3, seed three ordinary Host points, and remove its database
and container afterward. See [execution options](../../README.md#examples-and-operational-guides) for external
servers and cancellation. No service, background worker, or independent graph
entities are required.

[IndexCatalogContext](IndexCatalogContext.cs) explicitly declares four optional
indexes over the same mapped point rows:

| Name | Kind | Storage | Visibility |
| --- | --- | --- | --- |
| `nearby-fixed` | Two-dimensional k-d search | Process | Fixed |
| `nearby-live` | Two-dimensional k-d search | Database | Synchronous |
| `priority-fixed` | Nullable `long` priority | Database | Fixed |
| `priority-live` | Nullable `long` priority | Process | Synchronous |

Each index includes only `Active` points. Null priority sorts first; equal
priorities retain both nodes and use complete node identity to break ties.
Index structures do not introduce or rebalance business graph edges.

[IndexDemo](IndexDemo.cs) uses only public Graph APIs. It explicitly activates
each index with `RefreshAsync`, keeps fixed readers, changes coordinates,
priority, and membership through the coordinated Host save, and opens the live
indexes again. Finally, it rolls back to the Host savepoint and verifies the
restored live views through the same public query methods.

Expected point IDs:

```text
Nearest to origin: 1
Inclusive box [0,0]..[1,1]: 1, 3
Priority: null first, duplicate priorities retained: 3, 1, 2
Live nearest after moving point 1: 3
Live priority after excluding point 2: 3, 1
Fixed priority still contains the original points: 3, 1, 2
Live nearest after Host rollback: 1
Live priority after Host rollback: 3, 1, 2
```

Every snapshot reader is explicitly disposed. The Host owns its transaction,
`SaveChanges`, savepoints, and final commit; Graph never commits for it.
Persistent data remains in its mapped tables until explicit index removal or
the demonstration's owned database cleanup. A fixed reader's coordinates and
priorities describe the captured generation, not historical Host entities.

## Verify the actual demonstration

The public `IndexDemo.RunAsync` entry accepts an empty caller-owned schema,
the native server version, a borrowed `TextWriter`, and an explicit
`CancellationToken`. The console entry uses that same scenario. Consumer
tests invoke it directly with isolated databases and check its reported
results and final database state; they do not substitute an independently
seeded service scenario for the demo. The separate fresh-process startup
lane continues to check Docker client initialization.
