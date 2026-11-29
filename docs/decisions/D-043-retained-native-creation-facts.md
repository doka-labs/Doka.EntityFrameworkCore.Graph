---
id: D-043
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Retain native insertion facts independently of data provenance and optional read proofs"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-043 -- Retain independent native creation facts

## Context and Problem Statement

A declared Data value identifies who supplies an insertion value. It does not establish whether
omitting that value delegates to a database default. EF generation metadata also covers client
generators, so ValueGenerated.OnAdd alone cannot establish a server identity. Runtime and generated
graph models must preserve the same native insertion contract, including graphs without read proofs.

## Decision Drivers

- Keep one authoritative property descriptor and one source of insertion rules.
- Preserve omitted, explicit null and explicit zero as distinguishable inputs.
- Preserve ordinary and generated model behavior independently of optional proof configuration.
- Retain facts once; avoid runtime annotation recovery or invoking Host value generators.
- Require actual installed schema and persisted-row qualification before claiming native insertion.

## Considered Options

- Infer server behavior from ValueGenerated or the CLR property type
- Retain native creation facts independently of Data provenance and optional proof configuration
- Recover defaults and generation from removed runtime annotations during every mutation

## Decision Outcome

Chosen option: "Retain native creation facts independently of Data provenance and optional proof
configuration", because the same descriptor can serve mapping, generated transport and the native
writer without conflating independent facts.

Capture actual server-default presence, computed configuration, provider-qualified server identity
and insertion Save behavior. Preserve nullability and ValueGenerated through their existing property
authority. Retain no SQL body, default payload, client generator or Host constructor for this purpose.
The provider policy qualifies server identity from its actual typed metadata; a client Guid generator
or client sequence strategy does not become a server identity through a numeric or generation heuristic.

The creation property descriptor owns omission and assignment decisions. Omission requires actual
nullability or retained server-default, computed or server-identity facts. Assignment respects actual
insertion behavior and computed-column restrictions. Data remains the declared provenance even when
omission may delegate to a server default. An explicit null or zero never means omitted input.

The generated writer selects the complete creation-fact profile when any included creation property
has a server default, computed value, server identity, non-Never generation or non-Save insertion
behavior. This selection is independent of read proofs, adjacency and source-role naming. All retained
facts participate in the complete storage description and closed generated transport validation.

Older profiles remain readable. Absent facts grant no server-default, computed or server-identity
permission. Ordinary assignment and nullable omission retain their safe intrinsic property contract.
An ambiguous old generated model must be regenerated before an operation relies on missing server
creation facts. New default-bearing generated models select and transport the facts automatically.
Genuine trivial profiles retain existing byte compatibility; fixtures with real defaults or identity
generation explicitly exercise the new profile rather than claiming absent-feature equivalence.

### Consequences

- Good, because one retained contract serves ordinary and generated native writers.
- Good, because nullable fields and explicit values remain straightforward for callers.
- Bad, because old ambiguous generated models require regeneration before dependent native insertion.
- Bad, because each provider must qualify server identity and actual installed column behavior.

### Confirmation

Verify ordinary and generated default-bearing graphs both with and without read proofs. Cover literal
and SQL defaults, omitted values, explicit null and zero, computed destinations, actual server identity,
client-only generation, required columns without defaults and mixed definitions. Reject malformed
generated facts before publication. Verify genuine trivial profile byte parity separately. Native
schema and insertion tests must confirm provider metadata and persisted behavior; metadata tests alone
do not establish native insertion correctness.

## Pros and Cons of the Options

### Infer server behavior from ValueGenerated or the CLR property type

- Good, because it requires fewer retained fields.
- Bad, because client generation and server identity have different omission requirements.

### Retain native creation facts independently of Data provenance and optional proof configuration

- Good, because independent facts remain explicit and centrally consumed.
- Bad, because the generated transport must validate and preserve the additional facts.

### Recover defaults and generation from removed runtime annotations during every mutation

- Good, because rich design-time models can expose the original annotations.
- Bad, because actual runtime and generated models need not retain those annotations.

## More Information

This candidate preserves the typed creation-input contract and does not authorize a new public option,
implicit Host entity construction, automatic SaveChanges, stamp generation or transaction ownership.

### Re-evaluation Triggers

- Actual provider metadata cannot distinguish server identity from client-only generation.
- Ordinary and generated models disagree about insertion or omission permission.
- Native schema verification contradicts retained facts or cannot prove the required default behavior.

### Decision History

- 2026-10-31: Decision recorded with status proposed.
- 2026-10-31: Recording context: Record the implementation candidate with status proposed; native qualification is pending.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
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

### Implementation References

- [Source descriptors](../../src/Doka.EntityFrameworkCore.Graph/Mapping/GraphSourceDescriptors.cs).
- [Provider model policy](../../src/Doka.EntityFrameworkCore.Graph/Infrastructure/IGraphProviderModelPolicy.cs).
- [Generated model transport](../../src/Doka.EntityFrameworkCore.Graph/Design/GraphCompiledModelBindings.cs).

Evidence basis: Repository evidence only. Version-specific provider qualification is verified
  against its actual metadata and installed schema before implementation acceptance.

### Sources

- No external sources; repository evidence only.
