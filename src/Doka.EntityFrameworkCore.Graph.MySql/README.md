# Doka.EntityFrameworkCore.Graph.MySql

Runs [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) on MariaDB and MySQL through the
[Doka.EntityFrameworkCore.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.MySql) provider, with native queries, writes
and maintenance. One package serves both engines.

## Installation

The package targets `net10.0` and depends on `Doka.EntityFrameworkCore.Graph`,
`Doka.EntityFrameworkCore.MySql` and `MySqlConnector`, which NuGet installs with
it.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.MySql
```

## Usage

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseMySql(connectionString, version, provider => provider.UseGraphs())
    .Options;
```

The example registers Graph on the MySQL provider of a context.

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
