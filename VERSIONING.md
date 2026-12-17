# Versioning

## Public API

The public API of Doka.EntityFrameworkCore.Graph is:

- every element listed in `PublicAPI.Shipped.txt` of the projects under `src/`,
  with the behavior its XML documentation describes; the project
  `Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations` ships inside the
  package `Doka.EntityFrameworkCore.Graph.MySql`;
- the error codes in `GraphErrorCode` and the `GX-*` values of
  `GraphMappingException.DiagnosticCode`;
- the names in `GraphTelemetry`, the activity and metric names and their tags;
- the format of page positions and version proofs, and the database
  structures that the mapping adds to the migrations of the application.

Not part of the public API are `internal` types, also those that a package
makes visible to another package of this repository with
`InternalsVisibleTo`, and the texts of error messages. An application that
reacts to an error checks its code, not its message.

## Semantic versioning

Versions follow [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html):

- a major version changes the public API incompatibly, or moves to the next
  major version of .NET and EF Core;
- a minor version adds to the public API compatibly or deprecates an element;
- a patch version fixes behavior that contradicts the documentation, without
  changing the public API.

## Pre-releases

A pre-release carries the suffix `-rc.N`, for example `10.1.0-rc.1`. A
pre-release is not stable: its public API and behavior can change until the
stable version of the same number.

## Breaking changes

Each of these is a breaking change and needs a new major version:

- **Source:** code that compiled no longer compiles, for example a removed
  overload.
- **Binary:** an application built against the earlier version no longer runs
  without a rebuild, for example a changed return type.
- **Behavior:** the same call gives another result, for example a new error
  code for an input that was valid before.

Single changes are classified by the
[.NET rules for library changes](https://learn.microsoft.com/dotnet/core/compatibility/library-change-rules).

## Deprecation

An element is deprecated in a minor version with `ObsoleteAttribute` and a
message that names its replacement, listed under `Deprecated` in the
changelog, and removed no earlier than the next major version.

## Public API change detection

`Microsoft.CodeAnalysis.PublicApiAnalyzers` compares every build with
`PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`; a public element missing
from them fails the build, so every change of the public API is visible in a
pull request. Package validation (`EnablePackageValidation`) runs at pack
time and also compares each package with the last stable version on nuget.org,
which `PackageValidationBaselineVersion` in `src/Directory.Build.props` names.

## Package versions

The six packages are released together with the same version. Their major
version is the major version of .NET and EF Core they target: `10.x` targets
.NET 10 and EF Core 10. `Doka.EntityFrameworkCore.Graph` and the four provider
packages use internals of `Doka.Graph`, and the provider packages also those of
`Doka.EntityFrameworkCore.Graph`. Each package therefore depends on exactly the
version of the same release of the package it builds on, for example
`[10.1.0]`.
