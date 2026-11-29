---
id: D-039
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Complete graph-reference domains and qualified native instance comparison"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-039 -- Qualify complete graph-reference comparison

## Context and Problem Statement

A copied graph reference needs the complete graph-instance key, the existing
definition identity and a qualified store-address namespace. A relative key
must not match every bound graph. The address must remain useful without
retaining its producing context, connection, credentials or model services.
This follows the scoped identity contract in
[D-016](D-016-structural-identity-and-graph-rules.md).

Persistence comparison also needs the complete mapped key after conversion.
CLR equality alone cannot establish native equality for converted values,
binary components or text aliases. Conversely, an unknown text-alias rule
does not invalidate identical stored values or ordinary native graph queries.
Reference construction and compatibility checks must not open a connection
to discover an arbitrary collation rule.

EF convention metadata exposes comparison declaration provenance. Generated
runtime metadata removes that history and can expose mapping defaults where
the selected Host assertion survives at its declaration. Qualification must
separate observable evidence from unavailable history. Generated source can
also change method binding; successful source generation alone does not prove
the actual loaded comparer equivalent to the declared one.

## Decision Drivers

- Preserve complete scoped identity without treating an address as an
  existence, authorization, physical-server or incarnation proof.
- Keep normal reference use free of database IO and avoid requiring an alias
  comparer for identical complete provider values.
- Define conversions, equality and compatible hashing once, at their owning
  mapping/provider boundary, with no second component registry.
- Inspect all mapped graph-key sources for contradictory assertions, including
  sources other than the preferred instance source.
- Preserve explicit Provider precedence and reject model-only comparisons
  applied to a different provider CLR domain.
- Qualify actual generated behavior without executing manifest callbacks,
  guessing historical configuration or accepting arbitrary semantic rewrites.
- Keep copied values small and service-free; cache reusable comparison plans
  with immutable mapping metadata rather than Host execution state.

## Considered Options

- Qualified comparison from the selected actual EF declaration
- Use ordinary CLR reference equality for persistence comparison
- Resolve every reference comparison through SQL

## Decision Outcome

Chosen option: "Qualified comparison from the selected actual EF declaration", because
it preserves complete native identity while keeping exact-value reference use
pure and centralizing the conversion/equality/hash contract. Unsupported
nonexact aliases remain explicit rather than becoming false foreign instances.

This is a proposed technical refinement of the existing identity and mapping
contracts. Its implementation and passing qualification profiles do not record
operator acceptance or change the status of related records.

### Consequences

- Good, because complete definition/store domains prevent accidental cross-store
  or cross-definition consumption without retaining a context or secrets.
- Good, because exact converted values remain sufficient positive identity
  evidence under ordinary text mappings, including `utf8mb4_unicode_ci`.
- Good, because the same component composer serves stored representatives and
  qualified reference comparison without duplicating conversion rules.
- Bad, because arbitrary nonexact aliases require a qualified complete profile;
  some profiles remain undetermined without database IO.
- Bad, because an opaque Host comparison is an assertion about its declared
  domain, not an automatic proof of SQL collation semantics or callback purity.
- Bad, because stripped runtime history and upstream source rebinding impose
  explicit evidence limits and require actual generated-model controls.

### Confirmation

Run these checks with the repository's .NET 10 baseline and Docker available
for the Testcontainers database cases:

```sh
dotnet build Doka.Graph.slnx --configuration Release
dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.Tests \
  --configuration Release
DOKA_GRAPH_TEST_TARGET=mariadb123 dotnet test \
  --project tests/Doka.EntityFrameworkCore.Graph.MySql.Tests \
  --configuration Release -- --filter-class "*GraphReference*"
```

Expect zero build warnings/errors and passing common/reference tests. Verify
ordinary and actual generated `UseModel` behavior for same-CLR Model and
Provider declarations, inherited declarations, a distinct local Model versus
Provider assertion, and converted string-to-byte-array Provider inheritance.
Check equality and compatible hashing together.

Negative controls must reject foreign domains, unknown nonexact aliases,
all-family declaration conflicts, invalid available provenance, incompatible
types/conversions, changed actual comparers and retained manifest drift.
Safe implicit versus explicit reference receiver upcasts may compare equal;
different methods, boxing, downcasts, user conversions and argument conversion
changes remain distinct proof inputs. Mutation reference guards run before
dispatch, including idempotent no-op outcomes. This does not establish delivery
of a productive native writer.

Native controls must use actual lookup and uniqueness as their independent
oracle. Cover identical default-collation keys, case/accent/padding aliases,
qualified distinct keys, converter/binary components and the native local-key
query route. Pure reference/`NodeKey` operations must issue no database commands.
A deliberately incorrect Host assertion must remain distinguishable from a
successfully qualified native profile.

On 2026-10-30 the relevant Release build passed with zero warnings/errors,
the complete common EF suite passed 392 cases, and the targeted MySQL reference
group passed 69 cases. That group includes configuration-only controls and
database cases on MariaDB 12.3. These results cover the linked profiles,
including actual generated models; they do not establish arbitrary Host
expressions, other provider combinations or performance characteristics.
Future changes require fresh execution rather than relying on those counts.

## Pros and Cons of the Options

### Qualified comparison from the selected actual EF declaration

- Good, because complete converted components and a selected actual comparer
  preserve native identity without a comparison roundtrip.
- Good, because one authority validates and executes the same equality/hash
  assertion, while a bounded proof representation handles one harmless spelling
  difference in generated code.
- Bad, because unknown aliases and unrepresentable generated expressions remain
  explicitly unqualified; opaque Host assertions need independent SQL validation.

### Use ordinary CLR reference equality for persistence comparison

- Good, because it needs no mapping-dependent plan and remains appropriate for
  ordinary CLR collections with an explicitly chosen logical equality contract.
- Bad, because it can report a foreign instance for values that convert to the
  same native key, or disagree with native text and binary comparison.
- Bad, because reusing ordinary equality would hide the distinction between a
  caller-supplied comparer and provider-qualified persistence semantics.

### Resolve every reference comparison through SQL

- Good, because an actual database predicate can decide equality using its
  current native conversion and collation behavior.
- Bad, because reference consumption would require a live session, appropriate
  read view and database availability, violating the pure reference contract.
- Bad, because otherwise local compatibility checks would add roundtrips and
  database work; caching their answers would introduce further validity and
  lifecycle responsibilities.

## More Information

**Complete domain and address.** A bound reference combines the existing
definition identity, a versioned qualified store address and the complete
graph key. The current MySQL/MariaDB address profile names the provider,
transport, exact endpoint spelling, port and database. It qualifies one
explicit TCP endpoint with server redirection disabled. It does not resolve
DNS aliases or discover a physical backend. Credentials and connection objects
do not enter the value. Execution separately revalidates the selected native
route and database under the Host lifetime contract.

Core `GraphReference<T>.Equals` retains CLR key equality within the complete
domain. Its explicit comparer factory composes caller-supplied equality; that
factory does not attest SQL semantics. Relative values compare only within
their relative namespace and do not pass a bound facade's domain guard.
Copied bound values retain no context or model comparer. Keys still need stable
value semantics; wrapping a mutable key does not freeze it. Facades remain
subject to their captured Host rental even when a copied value survives its
producing context.

**Exact positive evidence and full qualification.** After the domain guard,
equal complete provider values after the actual mapped conversions suffice
for positive native identity. This remains available when arbitrary aliases
are unknown, and does not expose a partial native `IEqualityComparer` or hash
contract. A qualified full comparer supplies both equality and compatible
hashing. Its negative result reports another instance. Without that full
contract, a nonexact comparison reports an unsupported combination rather
than asserting inequality.

Descriptions and capability inquiry use domain and metadata support without
executing key converters or comparison callbacks. They can therefore report
an undetermined alias profile even when an exact-value terminal succeeds.
Native local-key queries retain their own qualified SQL route. No ordinal
fallback, collation emulator or blanket text-graph prohibition is introduced.

**One complete family.** The provider scans every graph-key source and selects
one consistent declaration per coordinate, even when the preferred instance
source has none. Conflicting typed equality or hash declarations prevent full
qualification. Every required text coordinate also needs known physical
collation facts and a declared comparison contract. Exact positive evidence
does not become a proof for arbitrary aliases merely because a family conflicts
or lacks information. One cached composer per immutable key descriptor
preserves the existing stored-representative comparison and builds the qualified reference
variant from the same component paths and conversions.

**Selected actual declaration.** While convention evidence exists, Provider
configuration takes precedence along EF's selected first-principal chain.
Otherwise the nearest Model declaration is eligible only when model/provider
underlying CLR domains coincide. Selection stops on self or cycles; it does
not search other principal branches for a convenient assertion. Actual
converter/provider configuration determines the provider CLR type even before
convention-time type mapping is initialized.

The descriptor owns the single resolver used by capture, validation and native
composition. Model selection reads the actual declaration's `GetValueComparer`;
Provider selection reads its actual `GetProviderValueComparer`. The selected
typed equality and hash expressions are validated together and applied after
the mapped conversion. A model-only ValueObject comparer is never applied to
its different provider string domain. A declared comparison still needs to
match SQL semantics for its asserted domain; its presence is not that proof.

**Stripped runtime evidence.** Public `IConventionProperty` configuration
evidence proves the selected channel and nearest origin when available.
`RuntimeProperty` does not retain that historical authority. Rebinding instead
checks the reachable origin, actual types/conversions, captures and selected
typed expressions. An observationally identical historical override cannot be
identified from those remaining facts. No private reflection or fabricated
configuration provenance fills that gap.

Only the observed exact `RuntimeProperty` mapping-default paths can be
normalized. For the same CLR domain, the effective provider comparison must
match the actual key comparer and mapping key comparer in typed equality and
hash. An intermediate Model getter may expose its mapping comparer only under
that proven fallback. For inherited Provider selection, normalization is
limited to intermediate properties; the Provider declaration's actual comparer
remains strict. A different converted provider domain must match the mapping's
actual provider comparer. Different custom overrides fail these checks. This
honors the selected Host assertion for Graph; it does not repair EF tracking
or EF key-comparer behavior.

**Closed manifest and bounded expression proof.** Comparison declarations select
manifest version 3, preserving channel, origin, provider type and typed
equality/hash expressions. Profiles without comparison declarations retain
their existing version 1/2 selection. Comparison metadata does not alter the
persistent adjacency storage shape. The known-type catalog and closed
expression grammar in [D-028](D-028-runtime-and-generated-graph-model-metadata.md)
still apply. Unknown or ambiguous tokens fail; manifest text does not authorize
arbitrary type loading or assembly scans. The manifest does not retain arbitrary
delegates or Host service captures. Reconstruction validates against actual metadata;
native execution uses the actual selected comparer, never a manifest callback.

One proof representation makes a safe implicit reference receiver upcast
explicit for the same `MethodInfo`. It preserves arguments, return/lambda
types and existing conversions. It does not equate different virtual method
declarations, boxing, downcasts, user conversions, argument conversions or
arbitrary algebraically similar expressions. The proof representation is not
compiled as an alternative execution engine.

**Generated method binding.** C# 14 can select span-based overloads for array
extension calls. An inline `Enumerable` comparer can consequently rebind to
another method when upstream EF emits extension syntax. A changed actual
method remains unqualified, even when a caller expects equivalent results.
The generated positive using exact static Host methods and BCL structural
byte equality/hash validates that profile only. It proves neither arbitrary
inline `Enumerable` reconstruction nor universal support for static Host
callbacks. New forms require their own actual generated positive baseline and
independent negative controls; no general semantic matcher is implied.

### Re-evaluation Triggers

- EF changes comparison provenance, generated setters, runtime getters or
  mapping-default behavior.
- C# or EF source generation changes actual method binding for a declared
  comparison expression.
- A new provider/address transport, native collation or converted key domain
  needs qualification beyond the tested profiles.
- A full-family conflict, an unknown physical text profile or an actual
  equality/hash drift reaches a reference consumer without rejection.
- A proposal would add comparison IO, retain Host execution state, broaden
  expression equivalence or alter the persistent layout for pure comparison.

### Shared configured-route projection

[GraphConnectionConfigurationCache](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphConnectionConfigurationCache.cs)
is consumed by the MySQL/MariaDB, PostgreSQL, SQLite and SQL Server reference
providers. Reuse requires the same connection and exact immutable configuration
string object. Weak references avoid retaining closed connections or raw
credentials; the captured projection contains allowlisted nonsecret route facts,
not a builder, connection string or native authority. Equal-content replacement
strings are reparsed because private SQLite store identity may differ.

The [SQLite reference provider](../../src/Doka.EntityFrameworkCore.Graph.Sqlite/Storage/SqliteGraphReferenceProvider.cs)
resolves relative paths and `DataDirectory` on every capture using the current
Host environment. That environment-dependent resolution is deliberately not
memoized as immutable configuration. The
[cache controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Storage/GraphConnectionConfigurationCacheTests.cs)
exercise reference identity, replacement and weak lifetime behavior. Native
execution address checks remain independent of this configured projection.

### Decision History

- 2026-10-30: Decision recorded with status proposed.
- 2026-10-30: Recorded the qualified ordinary/generated/native profiles and
  explicit runtime-history and generated-method-binding limits.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Recorded one weak configured-route projection owner across all four providers and fresh SQLite environment-dependent resolution.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-29: The decision-maker accepted the decision.
- 2026-11-29: Status changed from proposed to accepted.
- 2026-11-29: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: all ten test projects in default
  selection with no failures; the explicit Load, Comparison, Study and
  ContainerStartup lanes (117 native and 350 portable cases) with no failures;
  the native suite in six engine processes on MariaDB 10.11, 11.4, 11.8 and 12.3
  and MySQL 8.4 and 9.7 with no failures; all six portable targets with no
  failures; a JetBrains inspection run with no findings; and a package audit
  with no known vulnerable packages. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Wrote the reproduction commands for the Microsoft Testing Platform;
  the decision is unchanged.

### Implementation References

- [Core domain and store address](../../src/Doka.Graph/Identity/GraphReferenceDomain.cs)
  and [ordinary reference equality](../../src/Doka.Graph/Identity/GraphReference.cs).
- [Common comparison contract](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphReferenceProvider.cs),
  [domain/terminal binding](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphReferenceBinding.cs)
  and [pure NodeKey boundary](../../src/Doka.EntityFrameworkCore.Graph/Queries/GraphScope.Identity.cs).
- [MySQL address qualification](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphReferenceProvider.cs)
  and [shared component composer](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCanonicalComparer.cs).
- [Selected-channel resolver and proof](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphKeyDescriptor.cs),
  [capture](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelCompiler.cs),
  [manifest writer](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphManifestCodeGenerator.cs)
  and [actual-model reader](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphCompiledModelBindings.cs).
- [Binding/provenance/proof controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Access/GraphReferenceBindingTests.cs)
  and [actual generated positives and drift controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphCompiledModelTests.cs).
- [Native Unicode and independent SQL oracle controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReferenceNativeEqualityTests.cs),
  [converted/binary instance controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReferenceInstanceEqualityTests.cs),
  [address controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphReferenceProviderTests.cs)
  and [execution-route controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReferenceStoreBindingTests.cs).
- [Common mutation reference/no-op controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mutations/GraphMutationQualificationTests.cs)
  cover validation before dispatch; productive writer delivery remains outside
  this reference-comparison qualification.
- [D-026](D-026-typed-ef-roles-and-model-qualification.md),
  [D-028](D-028-runtime-and-generated-graph-model-metadata.md),
  [D-035](D-035-native-writer-read-basis-qualification.md) and
  [D-038](D-038-shared-native-session-lifetime.md) describe related ownership
  and qualification boundaries without changing their recorded statuses.

### Sources

- [EF Core 10.0.14 public convention-property comparison provenance](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/IConventionProperty.cs) (primary source; retrieved 2026-10-30)
- [EF Core 10.0.14 public property and first-principal metadata](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/IReadOnlyProperty.cs) (primary source; retrieved 2026-10-30)
- [EF Core 10.0.14 RuntimeProperty comparison getters and generated setters](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/RuntimeProperty.cs) (primary source; retrieved 2026-10-30)
- [EF Core 10.0.14 generated property comparison selection](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Design/Scaffolding/Internal/CSharpRuntimeModelCodeGenerator.cs) (primary source; retrieved 2026-10-30)
- [EF Core 10.0.14 comparer expression emission](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Design/Internal/CSharpRuntimeAnnotationCodeGenerator.cs) (primary source; retrieved 2026-10-30)
- [Microsoft .NET 10 C# 14 span overload-resolution change](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/10.0/csharp-overload-resolution) (primary source; retrieved 2026-10-30)
