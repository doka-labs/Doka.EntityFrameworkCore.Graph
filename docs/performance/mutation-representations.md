# Native mutation representation comparisons

## Runtime and allocation evidence

The [BDN measurement contract](../../benchmarks/README.md)
defines separate .NET 10 runtime/allocation workloads. Build/discovery, Dry
execution and repeated measurements are separate evidence gates; see the
current repair status. xUnit retains structural and
correctness controls. Historical tables retain their source scope; superseded
one-shot timing/GC samples do not justify a performance ranking or decision.

V12-V14 compare complete operations with the same public contract. The internal
call-local selections preserve a staged, rowwise and selected-initial-pair
reference. They do not add public tuning switches or a process-global strategy.
[D-063](../decisions/D-063-qualified-bulk-and-delta-representations.md) records
their ownership and qualification boundaries.

| Family | Reference | Candidate | Whole-operation costs to compare |
| --- | --- | --- | --- |
| V12 | Complete typed native input staging before effects. | At most 128 completely captured finite rows; spill larger/projected inputs. | Source enumeration/disposal, mapped scalar snapshots, table/index creation, input writes/reads, original/proof effects, correlation, rollback and cleanup. |
| V13 | Complete original readback immediately after each actual native insertion. | At most 16 actual native locator receipts, with one explicitly attributed complete original readback per group. | Every insert and locator transport remains; include protection, native matching, complete readback, claims, scalar buffers, typed output, and rollback. |
| V14 | Selected exact transitive R0 pair relation captured before effects. | Initial selected origins and admitted oriented one-hop facts; reconstruct R0 after effects. | Capture both old fact relations, all worksets/indexes, full initial/final closure work, output filters, Host effects, delta consumption and cleanup. |

The direct V12 owner existed before these comparisons. Merely constructing its
lazy stage object does not prove native staging occurred. Native tests inspect
the actual temporary input relation or native CREATE commands. Ordinary execution
uses the real direct candidate; requested correlated output uses the native
input stage even for small sources. This preserves binary string comparison
under a case-insensitive connection and the private exact decimal domain.
Actual recorded ordinals remain the join key; repeated correlations are valid.
Tests label the output fallback separately and do not count it as direct input.

Private decimal correlation uses MySQL/MariaDB decimal(57,28) and PostgreSQL
unconstrained numeric independently of Host property defaults. PostgreSQL retains
each actual input scale instead of imposing trailing zeroes on integral extremes;
SQLite retains exact TEXT transport. Extremes, 28-place
fractions and mixed scales roundtrip exactly and remain queryable. SQL Server's
precision-38 limit excludes full-domain decimal correlation output explicitly;
its ordinary mutation and Host decimal behavior are unchanged. Capability
inspection reports this before source enumeration or business writes.

V13 is a readback optimization. It does not batch INSERT commands or derive a
block of generated IDs from one LAST_INSERT_ID. MySQL/MariaDB input staging
advances by the actual native ordinal, including nonunit increment/offset and
gaps. The candidate obtains full stored logical identity from a native locator
match with an explicit ordinal projection. Input order and database output order
are independent. The stable non-payload SQL tag `doka-graph-generated-batch`
identifies this actual read path in native traces.

The bundled path currently qualifies an independent multigraph with one edge
source, no configured adjacency, no selected Host/private proof dependency,
no version precondition and no direct-group publication. Other combinations
retain the complete rowwise reference. This boundary avoids deferring required
per-original guard/proof publication behind later writes. Both typed data and
structure-only creation remain supported through the appropriate complete path.

V14 captures initial source selection before the callback. Reconstructing from
old edge facts while reevaluating an initial Host-subquery predicate against
new attributes would not reproduce R0. Initial origin facts therefore retain
that selection, and oriented one-hop capture independently covers admissible
continuations. No changed Host row or new incarnation supplies an old graph
fact. The stable SQL tag `doka-graph-old-view` distinguishes reconstruction in
native traces. The existing final-view and difference owners retain exact
net-delta semantics and effect lifetime.

The currently qualified reconstruction uses the complete unfiltered admitted
origin population, with no fixed anchors or extra traversal/data predicates.
Filtered origins use the exact initial-pair reference. Otherwise capturing
every one-hop fact could fail on a malformed disconnected branch which the
selected reference never traverses. A regression retains a valid selected
`1 -> 2` branch beside disconnected `3 -> missing`; requesting reconstruction
must preserve the reference outcome through that qualified fallback.
Completed R0 owns its result independently, so old node/step copies are
released before R1 capture and delta consumption.

Before a generated batch reads its staged rows, its input owner reserves the
complete bounded array, row administration and newly read native scalar cells.
Direct-stage values remain borrowed aliases and are not charged as duplicate
scalar copies. Mid-capture failure clears owned partial buffers and releases
the entire reservation. The native unit detaches the raw-input field before
execution so outer compensation cannot extend that buffer lifetime.

## Reproducible checks and measurement meaning

The native MySQL/MariaDB `GraphMutationComparisonTests` and common-provider
`ProviderMutationComparisonTests` / `ProviderGeneratedBatchComparisonTests`
exercise actual public consumers. They emit `MUTATION_INPUT_COMPARISON`,
`GENERATED_READBACK_COMPARISON` and `MUTATION_DELTA_COMPARISON` records.

Native MySQL measurements reuse `NativeOperationComparison`: actual session
counter deltas, observed EF/native command envelope, parameter/SQL size,
locking-command prefixes and Host materialization. EF command observations
alone do not count all raw ADO work. Runtime/allocation measurements belong
to the dedicated BDN mutation cases.
The portable input-table check issues one explicitly identified catalog probe
inside the consumer; its structural counters include that probe.

No measured time, allocation, RAM value or relative change is a test gate.
Finite fixed-input correctness, actual route consumption, source failure,
identity attribution, returned claims and rollback outcomes are functional
assertions. No execution or cross-provider performance winner is claimed from
test source or a single small workload.

## Executed qualification and observed work

The current .NET 10 native mutation slice passed all 26
`GraphMutationComparisonTests` and six `GraphBulkCorrelationDomainTests` cases
on each of MariaDB 10.11, 11.4, 11.8 and 12.3 plus MySQL 8.4 and 9.7. That is
192 passed mutation/domain cases across the joint provider's six native targets.
The recorded complete MariaDB 12.3 suite retains [two known transport failures](../../tests/README.md#known-external-transport-failures); passing this mutation slice does not claim a fully green native suite.

The current complete portable run passed 1710 tests with zero failures or
non-executed cases across SQLite file/memory and PostgreSQL 15, 16, 17 and 18.
It includes 168 `ProviderMutationComparisonTests`, 48
`ProviderGeneratedBatchComparisonTests`, 12 native correlation-domain cases and
one SQL Server offline correlation capability case. Eighteen additional
prepared-Host-save cases prove one shared before-definition preparation while
retaining native guards. Earlier portable capability/discovery assertion
failures are historical; they are not current blockers for this primary matrix.
SQL Server native execution was unavailable for this qualification, and its
precision-38 decimal-correlation boundary remains explicit.

The separate consumer assembly, without Graph friend access, passed all 630
cases across those six MySQL/MariaDB targets: 105 per target, including three
public maintenance and two graph-kind cases per target. A separate genuine
NestedSet coexistence suite passed 24 cases, four per native target. The
maintenance proof covers validation, truthful unknown preview counts,
write-paused rebuild without implicit save/commit, explicitly committed online
phases and fresh recovery after post-activation cleanup failure. Undirected
reverse ensure, identity-conflict rejection and mixed/parallel original
independence also pass through public APIs. This evidence does not extend the
V13 proof/adjacency qualification boundary.

The numeric comparison table remains the recorded MariaDB 12.3 measurement;
the later functional qualifications do not create new performance measurements
for the other engines or for the prepared-Host-save change.

The following observations include complete native operations and their owned
cleanup. Ordinary V12 cases also include an outer direct-effect group; the V13
cases request and consume generated references. Each count comes from the same
measurement envelope on the indicated path. Reference means forced staging,
rowwise readback or initial-pair capture, respectively.

| Workload | Observed commands, reference / candidate | Session Questions, reference / candidate | Native INSERT counters, reference / candidate |
| --- | --- | --- | --- |
| V12 two finite plain inputs, sync and async | 106 / 100 | 109 / 103 | 5 / 3 |
| V12 two finite typed inputs, sync and async | 109 / 103 | 112 / 106 | 5 / 3 |
| V12 two projected plain inputs | 106 / 106 | 109 / 109 | 3 / 3 |
| V12 two projected typed inputs | 113 / 113 | 116 / 116 | 3 / 3 |
| V12 two requested correlated outputs, sync and async | 107 / 107 | 110 / 110 | 5 / 5 |
| V13 17 plain originals, 16-row maximum readback | 572 / 347 | 575 / 350 | 35 / 35 |
| V13 17 typed originals, 16-row maximum readback | 590 / 365 | 593 / 368 | 35 / 35 |
| V14 five nodes, six originals, 12 initial nonself pairs | 264 / 304 | 267 / 307 | 10 / 13 |

This supports specific decisions:

- Retain small direct input capture for fully captured ordinary finite sources:
  it removed six observed commands in these two-row cases. Projection and
  correlated-output domains remain explicitly staged; their equal counts are
  the expected qualified fallback, not an unused optimization.
- Bundled readback removed 225 observed commands in each 17-row case. Native
  INSERT counters remained unchanged: this is not multirow insertion. Locking
  commands fell from 314 to 239 for plain input and from 331 to 256 for typed
  input; parameter counts fell by 424 in both cases. It is a qualified IO
  optimization with additional bounded locator, claim and readback ownership.
- Initial-pair capture remains the reference for explicit comparisons.
  The [changed-origin path](../decisions/D-078-operation-local-delta-frontiers.md)
  can now select a smaller set for unrestricted positive paths. The original
  comparison below measured full old-fact reconstruction.
  Old-fact reconstruction added 40 observed commands, 19 SELECT counters and
  three INSERT counters in this small cyclic workload, although observed SQL
  text decreased from 154272 to 142948 characters. Both paths returned exactly
  one added and two removed pairs for the selected output origin. Reduced
  retained old closure is not a demonstrated whole-operation win here.

None of these paths materialized Host entities in their native measurement
envelopes. That does not make their footprint negligible: even the two-row
ordinary direct cases observed 100 or 103 commands. Source protection, original
identity and complete mutation boundaries remain substantial work. The result
justifies the local command reductions, not a promise that this library will
be invisible in profiling.

Session Questions also includes native protocol and measurement-control work;
observed command envelopes alone are not all database statements. Native
`Created_tmp_tables` counts server-created temporary work, not only explicitly
owned Graph input tables. For example, the plain finite V12 paths both reported
323 temporary-table creations despite the candidate avoiding its private input
table. The portable PostgreSQL presence probe counts matching `pg_class`
objects, while SQLite counts tables; its observed three matching objects must
not be described as three input tables. Only absence/presence is compared.

Logical ownership is explicit even where byte attribution is unavailable.
V12 holds at most 128 captured scalar-row snapshots before native spill. V13
holds at most 16 pending original receipts per readback group. Its MySQL input
owner reserves `capacity * (cells + 2) + 2` logical records for newly read native
snapshots, or `capacity + 2` for borrowed direct aliases; locator ownership adds
one logical record plus its actual native locator fields. Claims, endpoint
protection, native tables and complete readback have separate real owners.
These are logical budget units, not allocated bytes or a process peak estimate.
The three passing common input-owner tests prove pre-capture cap rejection,
borrowed-array preservation and cleanup after partial native capture failure.
V14 retires its captured node/step copies after reconstructed R0 is complete,
before constructing R1, rather than retaining both old representations through
the effect consumer.

## Concrete maintenance scenario

If the existing compound generated key gains another server-produced component,
the Host EF mapping and explicit public key decomposition/composition define it
once. Both the single-row and bundled procedures must return the new component's
actual stored value, including a server default different from caller input.
Its mapped native property remains owned by shared mapping and creation validation.
The existing native insertion transport returns its complete physical locator;
both readback procedures project the selected complete original, then consume
the same canonical key constructor and claim checks. No additional string/hash
identity or input/output-order rule is introduced. The tests must include the
actual produced component and a native permutation/multiplicity boundary.

If a Host callback changes origin eligibility, old-view capture owns the initial
selection once; final evaluation owns the final selection. Filtered origins
currently use the exact initial-pair reference. Extending reconstruction to them
requires preserving the reference's validation scope, including disconnected
malformed branches; reevaluating mutable Host predicates is not a replacement. Both representations
consume the same net-difference builder. No permanent history, global callback
registry or provider-specific reachability implementation is required.

The expected maintenance tradeoff is explicit: the candidate adds bounded
capture/attribution state and a qualification boundary; the reference keeps
its immediate, direct execution. Their real native storage/work and failure
surface, rather than code-path count, determine the comparison outcome.
