---
id: D-041
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Technical mapping of optional finite instance-domain Host read-proof coverage"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-041 -- Map finite Host read-proof coverage

## Context and Problem Statement

Existing HasVersion/HasIncarnation and private storage bind components, not the complete writer set. A Rule insert can change participation without changing the owner row.
The optional proof contract needs consumed coverage and real native protection.

## Decision Drivers

- Keep existing EF/source/key/proof ownership and ordinary EF predicate evaluation authoritative.
- Bind finite exact sources and dependency domains without a new compiler or mutable model registry.
- Preserve complete controlled-writer/absence/ABA semantics, actual first-save discovery and compiled parity.
- Leave ordinary graphs without mandatory overrides, metadata stores or native authority allocation.

## Considered Options

- Infer complete coverage from existing version/incarnation roles
- Map finite coverage explicitly over existing roles
- Require one global revision and universal Host-save override

## Decision Outcome

Chosen option: "Map finite coverage explicitly over existing roles", because real C/B consumers need
actual bindings while proof values/source semantics already have owners. Proposed technical shape: GraphModelBuilder<TGraph>.HasHostReadProof<TDomainKey>(name,configure), with
an instance-domain builder selecting exact existing owners/sources and mapped dependency domain keys.
The typed coverage shape is an implementation candidate under the accepted optional complete-proof contract.
An optional Host-save adapter remains separately reviewable; accepted known-address UsingHost lifecycle operations retain their actual effect contract.
This metadata addition does not make an override or a new native selection flag mandatory and does not change current observer registration.

### Consequences

- Good, because actual metadata can drive first-save admission, old/current domain protection and capture.
- Good, because existing component ownership and native key/converter comparison remain centralized.
- Bad, because an enabled profile requires additional explicit configuration and native qualification.
- Bad, because metadata cannot prove arbitrary Host code's declared writer/dependency completeness.

### Confirmation

Test real ordinary/generated bindings, exact source kinds/named roots, mixed/private owners, key shapes,
shared entries and wrong/missing metadata. Execute Rule absence/move and V0/V1/V2 native counterexamples
through baseline/current comparison, coordinated Host saves, preserved EF command
registration and generated-output handling, and native transaction lifecycle checks.
Include the first SaveChanges before Graph<T>(). This confirmation requirement
is not itself an execution claim.

## Pros and Cons of the Options

### Infer complete coverage from existing version/incarnation roles

- Good, because it adds no coverage declaration.
- Bad, because component mapping cannot establish Rule absence protection or the complete writer set.

### Map finite coverage explicitly over existing roles

- Good, because C/B consume exact qualified mappings and reuse the existing compiler/manifest/index.
- Bad, because enabled mappings require explicit complete dependency/domain declarations and tests.

### Require one global revision and universal Host-save override

- Good, because one coordination point can cover a deliberately global workload.
- Bad, because mandatory integration and unrelated serialization change accepted optional/default behavior.

## More Information

Compile instance-domain data through existing key binders, manifest v4 and the model index.
Runtime locks/B/C/P/writer coverage and private/retained-generation producers remain required.

### Re-evaluation Triggers

- A required domain cannot be expressed by finite qualified instance-domain projections.
- Native tests expose a missing dependency/writer or an admitted absence without actual protection.
- A proposed API changes writer completeness, permits unknown late history or makes integration mandatory.

### Decision History

- 2026-10-30: Decision recorded with status proposed.
- 2026-10-30: Recording context: Record the proposed finite coverage binding. Metadata implementation and native C/B qualification remain open.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: Reverified the existing primary sources and recorded actual retrieval dates;
  preserved the technical decision and original recording/approval history.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-08: Moved the repository contract reference into Implementation References;
  retained the existing decision, recording date and proposed status.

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
- 2026-12-15: Corrected the implementation references to the implemented state; the decision is unchanged.

### Implementation References

These files implement the finite coverage binding:

- [Graph builder](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelBuilder.cs) and [declarations](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphDefinitionDeclaration.cs).
- [Shared compiler](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelCompiler.cs) and [selected facts](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphModelFactSelection.cs).
- [Manifest generation](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphManifestCodeGenerator.cs) and [runtime binding](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphCompiledModelBindings.cs).
- [Model-wide proof index](../../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostProofModelIndex.cs)
  and its [tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Proofs/GraphHostProofModelIndexTests.cs).

- [Accepted contract and acceptance groups](D-005-contract-and-acceptance-case-traceability.md).

### Sources

- [EF Core IUpdateEntry at the qualified commit](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Update/IUpdateEntry.cs) (primary source; retrieved 2026-11-03) supplies actual original/current entry property views; a coverage declaration does not replace native protection or writer qualification.
