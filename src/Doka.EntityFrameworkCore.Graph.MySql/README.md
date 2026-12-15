# Doka.EntityFrameworkCore.Graph.MySql

Runs [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) on MariaDB and MySQL through the
[Doka.EntityFrameworkCore.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.MySql) provider, with native queries, writes
and maintenance. One package serves both engines.

## Features

- Run graph queries, mutations and maintenance as native SQL on MariaDB and MySQL
- Register Graph with `UseGraphs()` on the `UseMySql` options of a context
- Keep the Graph schema in the migrations of the application
- Compute the reachability effects of local changes in large graphs from an optional change journal
- Install that journal with EF Core migrations, or guarded through `Doka.EntityFrameworkCore.SafeMigrations.MySql` 10.8.0
- Keep several cascading foreign keys to an edge on MySQL 9.6 and later with `UseMySqlGraphCascadeGuards()`
- Use Graph and `Doka.EntityFrameworkCore.NestedSet.MySql` in the same model

## Compatibility

| Package | .NET | EF Core | Databases |
| --- | --- | --- | --- |
| `10.x` | .NET 10 | 10.0.16 and later 10.0 releases, through `Doka.EntityFrameworkCore.MySql` 10.7.1 and later 10.7 releases | MariaDB 10.11, 11.4, 11.8 and 12.3; MySQL 8.4 and 9.7 |

## Installation

The package targets `net10.0` and depends on `Doka.EntityFrameworkCore.Graph`,
`Doka.EntityFrameworkCore.MySql` and `MySqlConnector`, which NuGet installs with
it. The application needs a MariaDB or MySQL server of a supported version;
on MySQL 9.6 and later, adjacency with multiple cascading foreign keys from
one parent to an edge needs `modelBuilder.UseMySqlGraphCascadeGuards()` and
the corresponding EF migration, or `innodb_native_foreign_keys=ON`.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.MySql
```

## Getting started

The example registers Graph on the provider and reads the descendants of a
person inside a transaction of the application:

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseMySql(connectionString, serverVersion, provider => provider.UseGraphs())
    .Options;

await using var context = new FamilyTreeContext(options);
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.RepeatableRead, cancellationToken);

var descendants = await context
    .Graph<FamilyTreeGraph>()
    .InGraph(familyId)
    .Structural()
    .ReachableFrom(personId)
    .ToListAsync(cancellationToken);

await transaction.CommitAsync(cancellationToken);
```

## Examples

### Set query budgets for the context

The example limits every graph search of the context unless a call sets its
own budget:

```csharp
options.UseMySql(connectionString, provider => provider.UseGraphs(graphs => graphs
    .QueryDefaults(new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromSeconds(5) })));
```

### Enable the change journal

The example requests the journal in the graph mapping; the next EF Core
migration installs its tables and triggers, which add work to every writer of
the mapped tables:

```csharp
modelBuilder.HasGraph<FamilyTreeGraph>(graph =>
{
    // Identity, instances, nodes and edges of the graph.
    graph.PreferChangeJournal();
});
```

### Check the registration from a library

The example lets a library on top of Graph check that the host registered
graphs before it builds its model:

```csharp
if (!GraphRegistration.IsGraphRegistered(options))
{
    throw new InvalidOperationException("Call UseGraphs() on the database provider.");
}
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.Graph](https://www.nuget.org/packages/Doka.Graph) | Graph identities, rules, values, options and failure information without EF Core |
| [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) | EF Core mapping, typed access, queries, mutations and maintenance |
| [Doka.EntityFrameworkCore.Graph.Postgres](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Postgres) | Native execution on PostgreSQL |
| [Doka.EntityFrameworkCore.Graph.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Sqlite) | Native execution on SQLite |
| [Doka.EntityFrameworkCore.Graph.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.SqlServer) | Native execution on SQL Server, a secondary target |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/README.md)
- [Provider setup](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/provider-setup.md)
- [Migrations](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/migrations.md)
- [When to enable the change journal](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/performance/scalability.md#optional-change-journal)
- [Support and qualification](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/support-and-qualification.md)
- [API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/)

## Feedback and support

Report problems and ideas in the
[issues](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/issues); the
[support policy](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/SUPPORT.md)
describes the channels and what is maintained.

## License

The package is licensed under `MIT`; see
[LICENSE](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/LICENSE).
