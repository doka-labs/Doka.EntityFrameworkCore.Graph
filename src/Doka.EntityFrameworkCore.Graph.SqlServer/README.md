# Doka.EntityFrameworkCore.Graph.SqlServer

Runs the shared routes of [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) on SQL Server
through the [Microsoft.EntityFrameworkCore.SqlServer](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer) provider.
SQL Server is a secondary target; the support document lists what is qualified.

## Features

- Run the qualified graph queries and mutations as native SQL on SQL Server
- Register Graph with `UseGraphs()` on the `UseSqlServer` options of a context
- Keep the Graph schema in the migrations of the application

## Compatibility

| Package | .NET | EF Core | Databases |
| --- | --- | --- | --- |
| `10.x` | .NET 10 | 10.0.16 and later 10.0 releases | SQL Server 2019, 2022 and 2025, with the routes the support document qualifies |

## Installation

The package targets `net10.0` and depends on `Doka.EntityFrameworkCore.Graph`,
`Microsoft.EntityFrameworkCore.SqlServer` and
`System.Security.Cryptography.Pkcs`, which NuGet installs with it. The
application needs a SQL Server of a supported version.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.SqlServer
```

## Getting started

The example registers Graph on the provider and reads the descendants of a
person inside a transaction of the application:

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseSqlServer(connectionString, provider => provider.UseGraphs())
    .Options;

await using var context = new FamilyTreeContext(options);
await using var transaction = await context.Database.BeginTransactionAsync(
    IsolationLevel.Serializable, cancellationToken);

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
options.UseSqlServer(connectionString, provider => provider.UseGraphs(graphs => graphs
    .QueryDefaults(new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromSeconds(5) })));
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
| [Doka.EntityFrameworkCore.Graph.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.MySql) | Native execution on MariaDB and MySQL |
| [Doka.EntityFrameworkCore.Graph.Postgres](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Postgres) | Native execution on PostgreSQL |
| [Doka.EntityFrameworkCore.Graph.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Sqlite) | Native execution on SQLite |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/README.md)
- [Provider setup](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/provider-setup.md)
- [Migrations](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/migrations.md)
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
