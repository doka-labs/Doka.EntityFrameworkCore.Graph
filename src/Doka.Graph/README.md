# Doka.Graph

Typed graph identities, rules, values, options and failures without Entity
Framework Core. It is the foundation of
[Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph), which maps graphs onto EF Core models; applications use it for
query options, exact costs, time windows and the handling of graph failures.

## Installation

The package targets `net10.0` and has no dependencies.

```sh
dotnet add package Doka.Graph
```

## Usage

```csharp
var failure = GraphFailures.Inspect(exception);

return failure?.Disposition is GraphRollbackDisposition.NoRollbackNeededHostUsable
    or GraphRollbackDisposition.ScopeRolledBackHostUsable;
```

The example decides after a failed graph write whether the Host transaction is
still usable.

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
