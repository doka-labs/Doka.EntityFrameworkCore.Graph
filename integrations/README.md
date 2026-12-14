# Guarded Graph journals

The optional .NET 10 companion uses the published
[SafeMigrations MySQL adapter 10.8.0](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql/10.8.0).
Graph.MySql ships this assembly in the existing NuGet package. No extra
Graph package, project reference or registration is required. PostgreSQL,
SQLite and SQL Server use transaction-local images for eligible operations
and do not install the MySQL trigger group.

## Local qualification

Run from the Graph repository root with Docker and the
[normal migration prerequisites](../tests/README.md#migration-qualification).

```sh
DOKA_GRAPH_MIGRATION_TARGET=all dotnet test \
  --project tests/integrations/Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests \
  -c Release
```

The journal suite selects MariaDB and MySQL profiles only. It uses the
design-time registration supplied by the NuGet package.

## Host configuration

Use the same options in the application and the EF tooling project.
The following calls can appear in either order.

```csharp
options.UseMySql(connectionString, serverVersion, static mysql => mysql.UseGraphs());
options.UseMySqlSafeMigrations();
```

NuGet selects the assembly through Graph.MySql's buildTransitive import
when the resolved compile assets include a stable SafeMigrations.MySql
version from 10.8.0 up to, but excluding, 11.0.0. The tested version is
10.8.0. Keep the import and the provider's design-time assets enabled in
the migration and startup projects. Without the adapter, SafeMigrations
rejects raw journal SQL during scaffolding. Generated guarded migrations
also require the adapter at runtime.

Graph resolves a single known type by reflection once per loaded provider
assembly. It caches the stateless handler or its absence. A context uses
typed operations only when its options include the MySQL SafeMigrations
registration. A shared service provider alone cannot enable them. Missing
runner services for a guarded context cause an error. Recheck the options
assembly and runner contract when upgrading SafeMigrations.

Ordinary EF hosts do not acquire a SafeMigrations dependency. The .NET 10
package tests cover separate startup and migration projects and untrimmed
single-file publishing on macOS Arm64. Trimming and Native AOT are not qualified.

The graph definition still selects `PreferChangeJournal()` once.
`UseMariaDbChangeJournal()` still requires MariaDB. Only the engine-specific
journal revision can run against its corresponding server.

The adapter produces a typed operation per complete installation or removal.
Generated migrations preserve the versioned coordinates and graph owner.
SafeMigrations binds the handler version and command fingerprint. No custom
SQL operation is accepted. A database may have only one journal owner.

Run migrations under exclusive schema maintenance with full visibility of
tables, indexes, constraints and triggers. Commands may commit independently.
The planner checks prerequisites after preceding host DDL. It compares all
nine trigger bodies, the private table owner digests, the domain and index
definitions and the host reference checks. A partial, modified or foreign
installation blocks the transition. Inspect the catalog and restore a known
complete state under maintenance before retrying. Never edit migration history
to claim successful deployment.

The ownership marker is present only on tables created through this adapter.
An installation previously managed by plain EF is intentionally rejected.
Retire it through its original owner before switching migration mechanisms.
Use the runtime migrator for guarded operations. A plain SQL script cannot
perform the required client-side catalog inspection.
