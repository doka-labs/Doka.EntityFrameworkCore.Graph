---
id: D-028
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Ordinary runtime bindings and deterministic generated Graph model metadata"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-028 -- Rebind closed Graph manifests to each actual EF model

## Context and Problem Statement

Ordinary EF model construction, runtime conversion, migration snapshots and
compiled model generation have different metadata lifecycles. Runtime
conversion removes some relational design annotations, including collation.
A descriptor cached only against the design model is therefore not a binding
for the actual runtime model used by a context.

Graph also supports pure application converters that cannot always be
reconstructed from generated source. Preserving ordinary-model support and
qualifying a generated-model profile are separate requirements. The model
ownership contract in [D-001](D-001-mapping-metadata-ownership-and-lifetimes.md)
and typed role contract in
[D-026](D-026-typed-ef-roles-and-model-qualification.md) remain in force.

## Decision Drivers

- Preserve qualified native facts before runtime annotation stripping.
- Bind every descriptor to metadata from its actual model.
- Keep contexts, builders and mutable declarations out of shared caches.
- Preserve native Doka design-time and runtime code generation.
- Use deterministic, versioned and code-generatable manifest values.
- Resolve only known types; never activate arbitrary manifest type names.
- Preserve ordinary converters while reporting generated-profile limitations.
- Distinguish snapshot/DDL parity from execution with a compiled `UseModel`.

## Considered Options

- Closed primitive manifest with per-model immutable bindings
- Cache convention descriptors by context or access CLR type
- Serialize declarations and delegates into model annotations

## Decision Outcome

Chosen option: "Closed primitive manifest with per-model immutable bindings", because
it separates code-generatable persistence from live expression bindings and
reconstructs descriptors against the exact model that consumes them.

The `Doka:Graph:Manifest` annotation contains a versioned deterministic
primitive grammar for declared graph metadata and its native facts.
Graph does not replace Doka's annotation or runtime-model generators.
The native generators carry the primitive annotation through their normal
snapshot and compiled-model output while retaining provider annotations.

Ordinary finalization stages pending bindings in a model-keyed weak table
after schema reconciliation and native-fact capture. A finalized convention
before EF's native runtime convention validates drift and transfers the
bindings into a short-lived runtime annotation on the now read-only source
model. It releases verification services before that transfer. EF's runtime
convention copies the bridge. Graph's subsequent finalized convention rebinds
descriptors to the actual design/runtime metadata, publishes them and removes
the bridge from both models in the publisher's success and failure paths.
The persistent manifest contains no live descriptors, delegates, builders
or contexts.

Generated models have no original convention-time cache entry. Their first
typed access reads the manifest, qualifies its closed shape and resolves it
against the actual model and known types. The resulting immutable descriptor
is then cached for that actual model.

### Consequences

- Good, because ordinary and generated contexts consume actual metadata
  rather than stale convention objects from a different model.
- Good, because the native provider keeps ownership of its code-generation
  behavior and native annotations.
- Good, because a manifest cannot select an arbitrary assembly or CLR type
  for loading or activation.
- Bad, because the manifest version, expression grammar and drift checks are
  compatibility surfaces that require focused negative controls.
- Bad, because a pure `Func` converter can remain valid for ordinary models
  while being outside the reconstructible compiled profile.
- Bad, because generated source that compiles still requires actual
  `UseModel` execution and semantic parity before support is established.

### Confirmation

The focused confirmation command is
`dotnet test --project tests/Doka.EntityFrameworkCore.Graph.Tests --configuration Release -- --filter-class "*GraphModelParityTests" --filter-class "*GraphCompiledModelTests"`.
First compare ordinary runtime metadata, design metadata and a generated
snapshot/property-bag roundtrip: definition identity, all active roles,
canonical keys and endpoint bindings, converters, table/column/native facets,
proof schema and offline DDL must agree.

Separately generate a real compiled model through the native Doka design
services, compile its generated source and execute a context with
`UseModel(compiledModel)`. Obtain typed Graph access, bind an instance and
inspect the descriptors and native metadata actually consumed. This must
preserve the reconstructed role expressions, all three endpoint tuples and
native provider annotations. A generated string, snapshot roundtrip or DDL
comparison alone does not satisfy this compiled execution check.

Adversarial probes must reject unknown manifest versions, malformed fields,
unknown/ambiguous type tokens, missing actual properties and nonreconstructible
compiled expressions. Verify that arbitrary type names cause no assembly
scan or `Type.GetType` activation. Verify removal of pending bindings from
both ordinary models on success and failure. Two actual models using the
same CLR context/access types must retain separate descriptors; cached
descriptors must not retain a context or a mutable declaration.

On 2026-10-29 the complete EF suite passed 129 cases after a full Release
build with zero warnings/errors. Ordinary/design metadata and an actually
compiled snapshot retain schema parity with zero relational differences.
All six definition profiles generated and compiled native Doka model
source, then obtained real typed access through `UseModel`. Additional
joined Guid/long keys, directed/undirected/mixed simple-owner paths and
same-name host assemblies with changed versions passed their own controls.
Five malformed/unknown/ambiguous manifest variants reject only after a
successful native-generated baseline. Two distinct contexts sharing one
fresh compiled model perform exactly one counted fixed-key reconstruction
and receive the same immutable descriptor with separate host bindings.
These are tested reconstruction profiles, not a promise for arbitrary
delegates or native query execution. EF 10 compiled
models do not support global query filters; ordinary-model filter support
does not remove that upstream limitation.

Native query execution remains pending and is not established by these models.

## Pros and Cons of the Options

### Closed primitive manifest with per-model immutable bindings

- Good, because primitive annotations are suitable input to native source
  generation while live ordinary bindings keep their own verified lifetime.
- Good, because actual-model rebinding makes metadata identity and cache
  ownership explicit.
- Bad, because closed grammar changes need versioning and parity tests.

### Cache convention descriptors by context or access CLR type

- Good, because a type-keyed cache is straightforward when a fixture has
  only one model.
- Bad, because the same CLR types can use different actual models and native
  options; the first descriptor can leak incorrect facts to later contexts.
- Bad, because a design-model descriptor is not a runtime metadata binding
  and cannot supply the missing entry for a generated model safely.

### Serialize declarations and delegates into model annotations

- Good, because ordinary in-process model construction can directly reuse
  its existing expression and declaration objects.
- Bad, because arbitrary delegates and builders are not a deterministic,
  code-generatable metadata format.
- Bad, because retaining live objects risks preserving mutable declarations
  or short-lived host state beyond their intended lifetime.

## More Information

The manifest uses closed primitive arrays and scalar values with an explicit
format version. Before the first release, the writer and reader consume one
complete manifest version 5 and storage format 4 grammar, even when optional
features are absent. Earlier development-only versions are rejected instead
of selecting fallback readers, arrays or defaults. GraphManifest owns the
version constants consumed by both directions. It records stable definition ordering and component order.
Its role and native-fact data are distinct from a transient in-process
fingerprint used to detect later convention changes. A runtime object hash
in that drift check is not a serialized identity or a deterministic manifest
type token.

Ordinary publication follows this order: reconcile schema before native
index budgeting; capture final physical facts and manifest; stage the pending
bindings outside model annotations; after the source model becomes read-only,
validate late drift and transfer the service-free bridge; run native
runtime-model conversion; rebind and publish immutable descriptors; remove
pending runtime annotations from both models. A failure inside the publisher
does not leave the bridge as a usable fallback. A native failure before that
publisher is a failed model construction, not a published Graph binding.
Capture and rebind must not assume that `ModelFinalizing` already supplies
initialized runtime relational mappings or permits runtime annotations.

The cache is a `ConditionalWeakTable<IModel, ...>` with synchronized first
publication per model/access. It holds immutable descriptors rebound to that
model. Context, tenant, connection, transaction, current operation, mutable
declarations and builders do not enter it. Host filters remain ordinary
EF expressions with their proper context evaluation rather than values
captured from the first context into Graph metadata.

Type tokens combine assembly simple name and full CLR name, with explicit
array/generic composition. AssemblyVersion alone neither defines model
shape nor supplies a stable application type token across rebuilds. Tokens
resolve only through model entities/properties, the declared access and
canonical key types, supported core types and declared handle types.
Ambiguous known tokens fail. There is no arbitrary `Type.GetType`, assembly
loading or assembly-wide type scan from manifest text. Reflection needed to
reconstruct a qualified expression remains bounded to those known types.

Ordinary models retain supported pure `Func` time converters even when their
implementation cannot be represented by the closed expression grammar.
That binding remains available in the ordinary model; generation records
an explicit compiled-profile qualification failure. It must never silently
drop the converter, choose a default or make structural/UTC-only behavior
depend on calendar reconstruction. Capturing a context, connection or tenant
inside a shared converter remains outside the permitted metadata lifetime.

Snapshot/property-bag reconstruction establishes only the facts actually
compared by that test. Native offline DDL establishes generated schema, not
query execution. A real generated compiled model must separately run through
`UseModel`; pure-converter and EF global-filter limitations must remain
visible. These distinctions also apply to the pending native query and
mutation qualification.

### Re-evaluation Triggers

- EF changes custom runtime-annotation copying or relational stripping.
- Doka changes native design services, annotation generation or finalizer order.
- A declared expression form needs a new compiled grammar production.
- Application rebuilds expose ambiguous type tokens or model-shape drift.
- Actual compiled execution differs from the ordinary descriptor or native DDL.
- An upstream EF version changes compiled-model global-filter support.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Separated transient ordinary bindings, deterministic manifest
  reconstruction and actual compiled-model execution proof.
- 2026-10-29: Verified runtime/design/snapshot and generated `UseModel`
  profiles, manifest rejection and shared-model reconstruction in the
  complete 129-case EF run.
- 2026-11-03: Consolidated the unreleased manifest/storage variants into one complete current grammar with explicit rejection of older version numbers; parity and malformed-input controls remain required. No compatibility promise for unpublished snapshots is introduced.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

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

- [Manifest grammar and drift check](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphManifest.cs),
  [manifest writer](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphManifestCodeGenerator.cs)
  and [closed rebinding reader](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphCompiledModelBindings.cs).
- [Schema/capture finalizers](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/GraphModelFinalizingConvention.cs)
  and [runtime publication/bridge cleanup](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/GraphModelFinalizedConvention.cs).
- [Actual-model cache](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelMapping.cs)
  and [immutable descriptor](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelDescriptor.cs).
- [Model parity controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphModelParityTests.cs)
  and [compiled-model controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Design/GraphCompiledModelTests.cs)
  passed for the runtime, snapshot/DDL and actual generated `UseModel`
  profiles described above.
- [D-027](D-027-model-index-ownership-and-schema-reconciliation.md) defines
  the native schema/fact capture boundary.

### Sources

- [EF Core 10 runtime-model convention](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/Conventions/RuntimeModelConvention.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10 relational runtime convention](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Metadata/Conventions/RelationalRuntimeModelConvention.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10 relational runtime initialization](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Infrastructure/RelationalModelRuntimeInitializer.cs) (primary source; retrieved 2026-10-29)
- [Doka 10.6.2 native snapshot annotation generator](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/6e2618140d821bd6befdf46181fcb82dca323c4f/src/Doka.EntityFrameworkCore.MySql/Internal/Metadata/CodeGeneration/MySqlAnnotationCodeGenerator.cs) (primary source; retrieved 2026-10-29)
- [Doka 10.6.2 native runtime annotation generator](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/blob/6e2618140d821bd6befdf46181fcb82dca323c4f/src/Doka.EntityFrameworkCore.MySql/Internal/Metadata/CodeGeneration/MySqlCSharpRuntimeAnnotationCodeGenerator.cs) (primary source; retrieved 2026-10-29)
- [Microsoft compiled-model limitations](https://learn.microsoft.com/en-us/ef/core/performance/advanced-performance-topics#limitations) (primary source; retrieved 2026-10-29)
