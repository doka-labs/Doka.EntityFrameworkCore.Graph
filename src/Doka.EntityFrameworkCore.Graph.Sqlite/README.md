# Doka.EntityFrameworkCore.Graph.Sqlite

Runs [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) on SQLite, as a file or in memory, through the
[Microsoft.EntityFrameworkCore.Sqlite](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite) provider.

## Installation

The package targets `net10.0` and depends on `Doka.EntityFrameworkCore.Graph`
and `Microsoft.EntityFrameworkCore.Sqlite`, which NuGet installs with it. The
loaded SQLite library must be version 3.46.1 or later.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.Sqlite
```

## Usage

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseSqlite(connectionString, provider => provider.UseGraphs())
    .Options;
```

The example registers Graph on the SQLite provider of a context.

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
