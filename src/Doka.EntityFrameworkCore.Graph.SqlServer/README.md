# Doka.EntityFrameworkCore.Graph.SqlServer

Runs the shared routes of [Doka.EntityFrameworkCore.Graph](https://www.nuget.org/packages/Doka.EntityFrameworkCore.Graph) on SQL Server
through the [Microsoft.EntityFrameworkCore.SqlServer](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer) provider.
SQL Server is a secondary target; the support document lists what is qualified.

## Installation

The package targets `net10.0` and depends on `Doka.EntityFrameworkCore.Graph`,
`Microsoft.EntityFrameworkCore.SqlServer` and
`System.Security.Cryptography.Pkcs`, which NuGet installs with it.

```sh
dotnet add package Doka.EntityFrameworkCore.Graph.SqlServer
```

## Usage

```csharp
var options = new DbContextOptionsBuilder<FamilyTreeContext>()
    .UseSqlServer(connectionString, provider => provider.UseGraphs())
    .Options;
```

The example registers Graph on the SQL Server provider of a context.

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
