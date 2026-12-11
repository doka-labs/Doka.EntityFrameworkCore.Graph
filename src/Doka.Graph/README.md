# Doka.Graph

Typed graph identities, rules, values, options and failure information without
Entity Framework Core. It is the foundation of
[Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph), which maps
graphs onto EF Core models; applications use it for query budgets, exact costs,
time windows and the handling of graph failures.

## Features

- Node references and edge keys, such as `SimpleEdgeKey<TNodeKey>`, that keep the graph they belong to
- Query budgets with `GraphQueryOptions`: elapsed time, examined transitions and retained search states
- Path, cost and journey results with an explicit outcome, such as `NoRoute`
- UTC time windows with `GraphTimeWindow` and `GraphWindowSet`, and calendar recurrence values
- Failure information after a failed write with `GraphFailures.Inspect`

## Compatibility

| Package | .NET |
| --- | --- |
| `10.x` | .NET 10 |

## Installation

The package targets `net10.0` and has no dependencies. Applications usually get
it with the Graph adapter of their database provider.

```sh
dotnet add package Doka.Graph
```

## Getting started

The example limits a shortest-path search with a budget and handles both a
missing route and an exhausted budget:

```csharp
var budget = new GraphQueryOptions
{
    MaxElapsedTime = TimeSpan.FromSeconds(2),
    MaxExaminedTransitions = 1_000_000,
};

try
{
    var result = await scope
        .WithQueryOptions(budget)
        .PathsBetween(source, target)
        .ShortestAsync(cancellationToken);

    return result.Outcome is GraphPathOutcome.Found ? result.Path : null;
}
catch (GraphBudgetExceededException exception)
{
    logger.LogWarning("The search stopped at {Limits}", exception.EffectiveLimits);

    return null;
}
```

## Examples

### Decide whether the Host transaction is still usable

The example decides after a failed graph write whether the Host transaction can
continue:

```csharp
var failure = GraphFailures.Inspect(exception);

return failure?.Disposition is GraphRollbackDisposition.NoRollbackNeededHostUsable
    or GraphRollbackDisposition.ScopeRolledBackHostUsable;
```

### Describe time windows

The example builds the UTC windows in which an edge is closed:

```csharp
var closed = GraphWindowSet.Create(
[
    new GraphTimeWindow(
        new DateTime(2027, 1, 4, 22, 0, 0, DateTimeKind.Utc),
        new DateTime(2027, 1, 5, 4, 0, 0, DateTimeKind.Utc)),
]);
```

### Read a cost path

The example reads the total cost and the steps of a cheapest path:

```csharp
if (result.Path is { } cheapest)
{
    Console.WriteLine($"Cost {cheapest.Cost} over {cheapest.Path.Steps.Length} steps");
}
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) | EF Core mapping, typed access, queries, mutations and maintenance |
| [Doka.EntityFrameworkCore.Graph.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.MySql) | Native execution on MariaDB and MySQL |
| [Doka.EntityFrameworkCore.Graph.Postgres](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Postgres) | Native execution on PostgreSQL |
| [Doka.EntityFrameworkCore.Graph.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.Sqlite) | Native execution on SQLite |
| [Doka.EntityFrameworkCore.Graph.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph.SqlServer) | Native execution on SQL Server, a secondary target |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/README.md)
- [Errors and failure information](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/guides/errors.md)
- [Limitations](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/docs/limitations.md)
- [API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/)

## Feedback and support

Report problems and ideas in the
[issues](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/issues); the
[support policy](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/SUPPORT.md)
describes the channels and what is maintained.

## License

The package is licensed under `MIT`; see
[LICENSE](https://github.com/doka-labs/Doka.EntityFrameworkCore.Graph/blob/main/LICENSE).
