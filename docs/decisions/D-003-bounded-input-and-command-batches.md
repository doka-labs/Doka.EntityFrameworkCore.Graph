---
id: D-003
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Bounded sequential input, payload-aware command batches, staging, and generated-key correlation"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-003 -- Form bounded input and command batches without changing mutation semantics

## Context and Problem Statement

The accepted set-operation contract supports complete collections and finite
synchronous and asynchronous input sources with bounded buffers. Database
staging is the reference route. A direct route for small inputs captured
completely and successfully remains a candidate to implement, compare, and
qualify. Both routes retain the same identity, conflict, generation, and
atomicity rules.

A fixed row count alone bounds neither wide keys nor large typed creation
values. A supposedly small input may become recognizable as large only at its
end. Open source readers can block subsequent write commands on the same
connection. At the same time, a single valid record must not become invalid
merely because it exceeds an internal preparation target.

This ADR documents the accepted contract for chunking and buffer ownership. The
implementation owners linked below provide the current implementation; concrete
runtime evidence is the TRX results of the CI and release runs. Acceptance is no
measured memory or throughput guarantee and establishes no further public
numeric batch default.

## Decision Drivers

- Consider rows, variable payloads, and actual provider limits together.
- Process valid data through a qualified route despite exceeding internal targets.
- Read sources sequentially at most once per execution attempt.
- Prepare large sets without mandatory complete CLR materialization.
- Preserve identity, value presence, generated identifiers, and rollback across chunk boundaries.
- Build small direct and large staging routes on shared semantics and clearly separated provider mechanics.

## Considered Options

- Payload-aware bounded batches with staged overflow and qualified single-item handling
- Fixed row-count batches for every input shape
- Complete materialization before selecting an execution route

## Decision Outcome

Chosen option: "Payload-aware bounded batches with staged overflow and qualified single-item handling", because
this route can combine the already accepted finite sources and staging/direct
candidates with variable payloads without turning this into further domain
rejection reasons or a second mutation semantics. The technical choice was
accepted under the documented delegated implementation authority.

### Consequences

- Good, because large variable values do not disguise arbitrarily many row buffers as equally sized, and small complete sources remain identifiable for the direct candidate.
- Good, because source completion, native limits, and input correlation are explicitly proven before the steps that depend on them.
- Bad, because chunking requires actual byte/parameter contributions or traceably conservative estimates and a dedicated single-item route.
- Bad, because a single large value and internal driver/source buffers rule out a general process RAM guarantee; some source/host combinations require another qualified route.

### Confirmation

The following evidence is required. Each test has a single Arrange/Act/Assert
sequence. Domain equivalence is also checked against independently derived
expectations, rather than only by comparing two implementations.

- Process the same input in different valid chunk divisions. Expect identical domain results, conflicts, adjacency effects, and requested net deltas.
- Verify the row/byte/parameter boundaries below with an unknown source length. Expect early flushing or staging without a second read or lost lookahead.
- Process a natively representable single item exceeding an internal target. Expect a qualified single-item route, rather than domain rejection because of the internal target.
- Verify a single item that no qualified route can represent natively. Expect a concrete provider/data prerequisite and complete rollback of partial domain effects.
- Verify a source that can be read only once and a source that reuses returned storage separately. Expect exactly one sequential enumeration and valid values until the last dependent command.
- Verify source errors, cancellation, and errors occurring only in Dispose or DisposeAsync. Expect no successful set-operation completion; already prepared working data are cleaned up and partial domain effects rolled back.
- Verify equal simple edges with initially absent, later explicit values across a chunk boundary, and conflicting explicit values. Expect semantic merging or the agreed conflict.
- Verify new multiedges with identical contents and generated identifiers containing gaps. Expect independent edges and proven input attribution without order or offset assumptions.
- Verify reader ownership, SQL order, parameter/command sizes, and cleanup for each provider route. Expect no parallel commands on an incompatibly occupied connection, hidden commit, or SaveChanges.

None of these acceptance checks is a hardware- or load-dependent timing, CPU,
allocation, or RAM threshold test. Footprint and overall effort are additionally
compared diagnostically and documented with their limits of applicability.

## Pros and Cons of the Options

### Payload-aware bounded batches with staged overflow and qualified single-item handling

- Good, because variable value width and actual native limits inform preparation, and the staging route remains available with unknown total size.
- Good, because an internal chunking decision changes neither a valid edge nor an externally visible atomicity rule.
- Bad, because size estimation, lookahead, and ownership handoff must be traceably qualified for every input/provider form.

### Fixed row-count batches for every input shape

- Good, because row limits can be determined directly without payload estimation.
- Bad, because the same count generates very different buffer and command loads depending on key/value width, while native parameter/byte limits still require separate handling.

### Complete materialization before selecting an execution route

- Good, because successful source completeness, total count, and a stable set of data for traversal could be available before all later decisions.
- Bad, because complete CLR materialization of large sets conflicts with the accepted bounded input buffers and would unnecessarily pull database projections into application memory.

## More Information

#### 1. Shared semantics and separate preparation quantities

Shared domain input preparation determines scope, node and edge identity,
type mapping, value presence, duplicate/conflict semantics, and required result
evidence. Direct and staging routes use it. Chunking decides only which finite
input subset is prepared or executed using which qualified provider mechanics.
SQL form, parameter encoding, returned data, and native limits belong to the
provider. Source and buffer ownership belong to the respective capture segment.

A chunking decision considers the following together:

| Quantity | Meaning |
| --- | --- |
| Row target | Finite internal target count for simultaneously prepared input entries. A known collection Count is a hint, rather than proof of completeness or ownership. |
| Payload target | Internal target size for values simultaneously prepared by Graph, including wide keys, variable creation values, and required independent copies. It is derived from actual sizes or conservative estimates. |
| Command limit | Maximum command/protocol size qualified for the concrete route, including SQL, placeholders, metadata, and encoded values. The payload target does not replace it. |
| Parameter limit | Parameter count permitted for the concrete command form and, where applicable, permitted individual parameter size. One input entry can have multiple mapped parameters. |
| Further native limits | Proven limits, such as row/column shape, returned data, or a provider operation. They apply to the form and version actually used. |

No numeric defaults, new public byte budget, or global configuration obligation
are decided. Internal preparation targets are soft: they determine flushing,
route changes, and targeted single-item handling. Hard native limits, however,
are prerequisites of a concrete route. A smaller internal target must not be
reported as a purported provider restriction.

Accounting distinguishes input values, encoded command/parameter buffers,
lookahead, correlation values, and generated return values already received.
If two sets of data are alive simultaneously, both belong to the footprint;
a bounded input row count alone does not prove a bounded overall CLR pipeline.
In particular, drivers, EF, or the source itself may buffer additionally.
Source objects not retained by Graph and database staging are reported as
separate costs rather than treated as free.

The payload target is neither exactly measured peak RAM nor a ceiling for
the process, GC capacity, or database storage. Search budgets follow the
separate [shared search resource accounting](D-002-shared-search-resource-accounting.md).
Batch preparation introduces no fourth public search-budget dimension.

#### 2. Size determination without advance materialization

Lengths, sizes, and encoding contributions are determined only from the
mapped values actually required. A fixed-width native component has a
mapping-derived contribution. For text, binary data, and other variable
values, existing lengths, qualified conservative encoding bounds, or the
encoding already required are used. SQL/parameter metadata and required
copies must not be omitted. A CLR character counter is not automatically
the protocol byte count.

No source is traversed in advance, no complete record duplicated solely for
counting, and no entire collection materialized for Count. Unknown length
means neither zero nor infinitely available space. Where the mapped value
supports incremental preparation and the provider qualifies corresponding
parameter transfer, the contribution may be determined incrementally.
Otherwise, at most the current single item is prepared into the required
stable representation and then treated as a potentially large single item.
This grants no invented streaming protocol to an arbitrary mapped property.

An estimate may trigger the internal flush decision conservatively early.
It proves a hard native limit only if it represents an upper bound valid for
that limit. Otherwise a route with proven bounding or concrete provider
validation is required. Numeric overflow in the size/parameter sum is detected
and leads to splitting or single-item handling; it must not suggest an
undersized contribution. No diagnostic writes domain keys, payloads, or
parameters to logs.

#### 3. Chunking sequence

The following sequence applies to an already qualified source/host combination.
The steps establish neither a particular buffer type nor a public batch API.

1. Receive an input item from the source exactly once and assign a stable operation-local input ordinal. Basic mapping/shape errors are handled under the existing mutation contract.
2. Capture required values so that they remain valid until the last dependent consumer. Determine required size/parameter contributions; include existing capacity and lookahead.
3. If adding the new item to a nonempty chunk would exceed an internal row/payload target or a native command/parameter limit, complete the existing chunk through the qualified route. The item already read remains owned by preparation as lookahead and is not read again.
4. If the item fits in an empty regular chunk, include it there. Exactly reaching a quantity is permitted. If the item alone exceeds an internal target, the single-item contract below applies. An internal target exception does not bypass an actual native limit.
5. Only after successful chunk consumption and the end of all dependent readers, commands, and correlations, release values no longer required for it or reuse storage. Then continue with the same lookahead or the next item.
6. After the source ends, handle the last nonempty chunk and prove successful Dispose/DisposeAsync completion of the source. Only then is capture considered complete. Empty chunks trigger no artificial creation.

The target check occurs before the next item is added to the collection
buffer. The current item may already have been delivered materialized by the
host or enumerator. This unavoidable single-item ownership and required
lookahead are explicitly accounted for; the internal target is therefore not
reported as an absolute byte maximum. When a large single item is recognized,
an already populated chunk is released first insofar as correct continued
processing permits. Arbitrarily many items read ahead are not a permitted
exception.

If a concrete source form does not permit writing a chunk while the source
remains open on the same connection, step 3 does not authorize violating this
reader boundary. Another qualified source route is then required in advance,
as described in section 8. A source's purported finiteness does not prove
that such a route exists.

#### 4. A single large valid item

A single otherwise valid item exceeding the internal payload target is no
domain mutation error. The following priority order applies:

1. A qualified, natively representable single-item command may execute with explicitly declared target overrun. No further input items are accumulated.
2. A qualified native parameter/data transfer route may be used if it preserves mapped values, the transaction, and required returned data unchanged. General support for streamed values is not claimed.
3. Appropriate smaller native work steps may be used for another qualified staging/command form if they produce precisely the same stored value and atomic operation. A column is not split into independent partial values without such proof.
4. Only if no promised qualified route can represent the item under its actual mapping/provider/host conditions is that concrete capability limit reported. Internal row/byte targets provide no justification for it.

If the valid representation of a single value is unavoidably large,
documentation must not promise a constant small memory requirement. A database
staging table does not automatically remove individual-value, row, protocol,
or return-value limits. An actual limit detected only by the provider remains
an error of the entire atomic operation and requires the same rollback/cleanup
contract as other provider errors.

#### 5. Small complete input and switching to staging

The direct candidate is permitted only for completely captured finite input
whose stable input data simultaneously retained by Graph fit within the
row and payload targets qualified for that candidate. The concrete direct
command form, generation, reader sequence, and result requirements must also
fit. A small count alone, a collection type, or a previously known Count
replaces none of these prerequisites.

A source not yet completely read can only be a direct candidate. No
authoritative host edges or their adjacency are changed yet. Source end and
successful disposal must be established. If the capture limit is exactly
filled, the source may be requested once more to determine its end. Any item
thereby delivered is the tracked lookahead and ends classification as small
complete input. It must not be discarded or retrieved by enumerating again.

If another item does not fit, preparation switches to the qualified database
staging route: transfer the existing stable prefix in chunks, release it as
soon as its values are safely captured there, adopt the lookahead, and continue
reading the same source. Switching requires neither a new enumeration nor a
second complete CLR copy of the prefix. If the source later fails, preceding
staging was preparation; it establishes no successful partial mutation.

A directly prepared single-item operation exceeding the target is no proof
of the general small direct route. It can occur only under its own qualified
single-item contract. The reference and direct candidate are later compared
for maintenance effort and overall footprint; neither a claimed production
winner nor a fixed switching threshold is established here.

#### 6. Chunk boundaries do not change a domain set

Database staging preserves the required typed input contributions with scope,
stable ordinal, and value presence. Wide or composite identifiers are not
reinterpreted as a lossy string. Required prevalidation, merging, and conflicts
apply to the entire operation, rather than only the current chunk.

The internal ordinal uniquely identifies a captured contribution within the
operation and survives flushing and route changes. It promises no new public
ordering and replaces no explicitly requested domain correlation. Its
generation must neither overflow nor collapse different contributions. A
server-side projection requires corresponding contribution evidence qualified
for it; an arbitrary SQL return order creates no stable input identity.

Example for a simple named or set-like relationship: an early contribution
specifies A -> B without an explicit creation value; a later one specifies
the same relationship with an explicit value. An internal flush must not
create an artificial conflict through defaults already assigned. Two
conflicting explicit values are not silently resolved by Last-write-wins,
Ignore, or chunk order. The agreed central conflict rule applies to both routes.

For explicit creation of multiedges, however, two contributions with identical
contents are two independent new edges. A global DISTINCT or endpoint signature
does not replace this contract. An internal ordinal is only a correlation
within the operation, rather than a new public or permanent edge identity.

A qualified database projection remains an independent server-side input route
under the same mutation contract. Where the projection can be staged directly
and natively, no complete enumeration or counting list in application memory
is required. The source relation must not expand unnoticed through its own
target writes; the initial view, scope, and required coordination remain
part of its qualification.

#### 7. Generated identifiers and outputs

The complete mapped identity actually stored is authoritative. For requested
correlated references, every input contribution must be uniquely connected
to its generated identity. Temporary EF values, assumed return order, first
ID plus offset, and equal endpoints or data are no such proof. Gaps, trigger
effects, explicit values, and composite keys must still be handled correctly.

Per-row capture remains the accepted reference. Batched procedures remain a
candidate to implement, compare, and qualify with proven attribution. Both
use the same correlation and reference contracts rather than introducing
different generation rules. Existing host generation is not replaced for
more convenient batching.

Without a requested public reference list, no such list is created merely
for the algorithm. Required actual original-edge keys for adjacency maintenance
and other derivations are still captured. A return route qualified for
count/maintenance needs does not automatically prove additional input
correlation, and vice versa. Required return values and correlation data are
adopted in chunks or retained natively. A still-open return reader does not
authorize subsequent incompatible write commands.

Result evidence retains its agreed work scope. A reference already handed
to the host or a callback is no proof of commit. Errors in requested returned
data, attribution, or a callback remain errors of the entire operation.
External callback side effects are not automatically undone by a database
rollback; the host must consider this in further processing.

#### 8. Source, reader, transaction, and retry

A finite synchronous or asynchronous source is read sequentially at most once
per execution attempt. There is no advance counting pass, hidden replay,
parallel MoveNext, or read-ahead without bounded ownership. A failed enumeration
is not continued through a second attempt on the same enumerator. A host retry
requires a suitable new or reproducible source and the existing retry contract;
this does not make Create idempotent.

Completeness includes successful Dispose/DisposeAsync completion. Until then,
the accepted reference preparation changes no authoritative host edges or
adjacencies. Database working data and required locks may be created during
preparation; preparation is therefore neither free nor generally lock-free.
Source side effects cannot be undone by database rollback.

An EF/database source reading from the same host connection can keep its reader
open even between two delivered items. Small CLR buffers do not close this
reader. The provider route therefore requires either a qualified server-side
projection/staging path or a source form whose reader is actually closed before
each subsequent command. An independent host source without such a reader can
be staged in chunks. This creates no hidden second connection, second
transaction, or general promise of arbitrary streaming combinations. An absent
qualified source/host route is identifiable as a concrete capability limit
before domain effects.

All chunks belong to the same atomic set operation in the compatible host unit
of work. Flushing means no commit, and Graph calls no SaveChanges. Source end,
identity correlation, authoritative changes, adjacency/guard maintenance,
requested deltas, and returned data must all succeed. Errors or cancellation
must not yield successful partial creation. Qualified savepoints or otherwise
the required complete host abort remain the already agreed rollback routes.

Native temporary working sets remain bound to their session. Installed work
tables are usable only under their explicitly configured transaction and
cleanup contract. Creation, use, and removal must cause no hidden commit.
This applies to the entire command sequence, rather than only the INSERT
command. For example, cleanup must not generally treat TRUNCATE as a
transaction-neutral synonym for removal. An aborted session is not silently
replaced with a new one.

#### 9. Ownership and release

Preparation owns only the stable value representations it requires. A readonly
View, Span, or Memory does not own the underlying storage. For a source that
modifies the same buffer after MoveNext, Graph must stabilize required values
before that step through a qualified ownership handoff, lease, or independent
capture. The supported source form must permit this lifetime; no general deep
clone of arbitrary host objects is promised.

Storage may be reused only when input consumption, the command/provider,
returned data, and required correlation no longer access it. This also applies
if an asynchronous method has already returned from its invocation while the
command is still running. A pool return occurs only after all owners finish;
references to payloads no longer required are removed. Unused capacity and a
cache for immutable metadata must not retain operation-related payloads or
identifiers.

On cancellation, the source, readers, commands, working relations, and buffers
are ended according to their ownership order. A canceled token must not prevent
required cleanup. Cleanup and rollback errors become identifiable rather than
reporting success or clean reuse of a session with unknown occupancy. This
creates no persistent Graph replay, delivery, or background cleanup service.

#### 10. Manually derived boundary cases

The letters stand for positive internal targets/limits in the respective
evidence fixture. They establish no numbers for later operation.

| Case | Expected derivation |
| --- | --- |
| Exact row target R | R stable entries still fit. Another delivered entry is lookahead and, with a permitted source, triggers flushing or departure from the direct candidate. EOF without another entry and successful disposal can confirm small complete input. |
| Exact payload target B | Two contributions B/4 and 3B/4 fit together if these sizes and other limits are qualified. Another positive contribution no longer belongs in this chunk. |
| Different width | One narrow entry and one entry with many variable bytes can reach the byte target before the row target. Earlier flushing must not split the overall domain set. |
| Parameter limit P | If each row contributes k parameters and the command has f fixed parameters, n*k+f <= P must hold. A chunk fitting within R and B is still split before parameter overflow. |
| Large single item | A valid contribution with B+delta and delta > 0 is handled alone through a qualified route. Its footprint is disclosed; B is no rejection reason. |
| Unknown length | The unknown remaining length of a source that can be read once requires no Count. A populated direct prefix and the next item switch to staging without rereading. |
| Copied lookahead | If the just-delivered value is borrowed only until the next MoveNext, its required stable capture counts simultaneously with the old chunk. There is no claim that this peak data size is exactly B. |
| Late source error | Already staged chunks and an error occurring only in DisposeAsync yield neither successful set-operation completion nor authoritative partial creation. |
| Equal new multiedges | Two identical Create contributions with ordinals 7 and 8 remain two edges. Generated keys 40 and 45 are correlated only with proven attribution; 40+Index is no derivation. |
| Returned data required | Requested attribution can require a smaller command group or another qualified route than a count receipt. Correlation is not dropped in favor of the larger group. |

### Re-evaluation Triggers

- A mapping introduces a new variable value form or ownership/encoding form for which no reliable chunking decision exists.
- The provider, driver, or EF changes parameter/command limits, reader lifetime, internal buffering, transaction effects, or generated return values.
- A comparison demonstrates unexpected simultaneous buffer ownership or a qualitatively different overall footprint for narrow or wide inputs.
- A new input form or native set-operation route can demonstrably preserve the same atomic contract including input correlation and requires different internal chunking.

### Current typed set parameter representation

[GraphUniformBatchColumn](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphUniformBatchColumn.cs)
classifies one eligible immutable column in the current command chunk. The
[native set writer](../../src/Doka.EntityFrameworkCore.Graph.MySql/Queries/Results/MySqlGraphSetTable.cs)
and [shared relational set writer](../../src/Doka.EntityFrameworkCore.Graph/Queries/Relational/Sets/GraphRelationalSetTable.cs)
reuse one typed parameter for that column only. Rows, sequence attribution and
command limits retain their existing contracts. No reuse crosses columns or
chunks. Unconverted mappings and the exact EF `EnumToNumberConverter<,>` are
eligible; custom/composed/subclassed converters, mutable values and unsupported
CLR types keep their per-cell binding path. The classifier never invokes custom
equality or a converter to decide reuse.

[Shared classifier controls](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Storage/GraphUniformBatchColumnTests.cs)
and [native set controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphSetUniformBatchTests.cs)
cover fallback and typed native results. This is a result/workset representation
optimization, not a new bulk input semantics or public batch option.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: Payload-aware chunking documented as a technical elaboration of existing source, staging, generation, and atomicity contracts; no historical acceptance or implementation claimed.

- 2026-10-29: Record incorporated into the standalone repository corpus; sources and contract/case identifiers preserved. Incorporation grants no new acceptance or implementation confirmation.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Recorded the shared immutable-column/chunk parameter owner and its typed native/reference fallbacks.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
- 2026-11-29: The decision-maker accepted the decision.
- 2026-11-29: Status changed from proposed to accepted.
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.

### Implementation References

- [Shared input batch](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphMutationInputBatch.cs) and [typed layout](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Relational/GraphMutationInputLayout.cs) preserve presence and typed correlation.
- [Database input stage](../../src/Doka.EntityFrameworkCore.Graph/Storage/Relational/Mutations/GraphRelationalDbMutationInputStage.cs) bounds captured input while retaining native staging/attribution responsibilities.
- [Input reader tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mutations/GraphMutationInputReaderTests.cs) and [batch tests](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Mutations/GraphMutationInputBatchTests.cs) cover source/correlation/cleanup behavior; their results are the TRX results of the CI and release runs.
- [Shared query accounting](D-002-shared-search-resource-accounting.md) remains separate from internal payload-aware preparation; no public batch tuning or hardware-sensitive performance gate is introduced.

### Sources

- [EF Core efficient querying](https://learn.microsoft.com/en-us/ef/core/performance/efficient-querying) (primary source; retrieved 2026-10-28). Describes projection, streaming, buffering, and additional internal buffering. Small input chunks retained by Graph do not prove a globally unbuffered pipeline.
- [C# asynchronous streams](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/generate-consume-asynchronous-stream) (primary source; retrieved 2026-10-28). Describes asynchronous enumeration, cancellation, and asynchronous disposal; this does not yet promise finiteness and repeatability for an arbitrary source.
- [MySqlConnector connection reuse](https://mysqlconnector.net/troubleshooting/connection-reuse/) (primary source; retrieved 2026-10-28). Describes the single-operation limit and prohibition of further commands on a connection with an open reader.
- [MariaDB statements causing implicit commit](https://mariadb.com/docs/server/reference/sql-statements/transactions/sql-statements-that-cause-an-implicit-commit) (primary source; retrieved 2026-10-28). CREATE/DROP TEMPORARY TABLE are exceptions; TRUNCATE, including for temporary tables, and separate index DDL must not generally be treated as transaction-neutral.
- [EF Core transactions](https://learn.microsoft.com/en-us/ef/core/saving/transactions) (primary source; retrieved 2026-10-28). Automatic SaveChanges transactions and savepoints do not replace a qualified contract for custom multistage command sequences.
- [MySQL LAST_INSERT_ID](https://dev.mysql.com/doc/refman/8.4/en/information-functions.html#function_last-insert-id) (primary source; retrieved 2026-10-28). The first automatically generated value is neither a list nor general attribution evidence for a multirow insert.
- [MySqlCommand.LastInsertedId](https://mysqlconnector.net/api/mysqlconnector/mysqlcommand/lastinsertedid/) (primary source; retrieved 2026-10-28). The property returns the first automatically generated AUTO_INCREMENT value of the last statement, rather than the unique attribution of all input contributions.
