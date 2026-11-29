---
id: D-045
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Authoritative native metadata, protection inputs and result ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-045 -- Bind native read authority to its actual inputs and original reader

## Context and Problem Statement

An EF interceptor can replace a reader or change command parameters. A genuine locking command
can therefore coexist with a fabricated catalog answer, synthetic equality result or a read over
another empty prefix. None of these results proves the originally requested physical object or
range. Repeating a Host converter to construct an expected value can also produce another value.

## Decision Drivers

- Keep one authority for native execution observations and qualified physical facts.
- Preserve Host converters, original failures and the returned EF owner's cleanup responsibility.
- Bound read buffers and keep ordinary application reads outside stronger observation machinery.
- Prevent mutable binary inputs or permissive Host equality from changing the requested range.
- Retain one conversion per parameter and avoid duplicate envelope arrays.

## Considered Options

- Trust the returned EF reader and command's current parameter values
- Add separate observers and result checks for each catalog, range and comparison producer
- Share the native execution observer, immutable expected inputs and original driver projection

## Decision Outcome

Chosen option: "Share the native execution observer, immutable expected inputs and original driver
projection", because execution, input identity and result provenance must describe the same read.

Authoritative catalog and protection reads use the existing lease-bound native execution observer.
An original driver reader must be observed from the actual correlated dispatch. Scalar values used
to qualify a table, compare native coordinates or publish a protected range come from that reader.
The returned EF reader retains cleanup ownership, including wrappers with independent cleanup
failures. Failed or ambiguous correlation grants no authority.

Each parameter is created through its actual relational mapping once and bound as that converted
native parameter. Expected provider values and dispatched mutable values receive independent
snapshots through the common snapshot primitive. Provider comparers supply snapshot behavior;
they do not define permission equality. Matching preserves carrier type and exact supported native
representation, including binary bytes, string ordinal values and temporal representation.
Parameter names, direction, nullability, type, size, precision and scale remain part of the seal.
Changes at initialization, execution or result callbacks cannot change the admitted request.

Only the local sealed-read builder supplies the envelope array. It transfers exclusive ownership
to the existing observer and never mutates or reuses it afterward. Empty envelopes use the shared
empty array. This removes a redundant envelope copy while retaining the independent value copies.
Ordinary Host EF reads keep their normal consumption contract. Graph-owned authoritative reads
and protected workspace writes use the same observer only for their explicitly qualified purpose.

Physical range acquisition drains the full genuine native range before publishing a capability.
Bounded pages require that live range, the original frame and the complete physical primary-key
seek tuple. Scalar pages and cursor tuples own their snapshots independently. Page reservations,
partial failures and final disposal use the existing common execution accounting and cleanup.
These physical capabilities confer no logical source participation or historical proof membership.

### Native inputs, model values and source participation

A model decoder can be lossy. A decoded payload is therefore not the physical address of its source
row. Complete source primary-key comparisons borrow the actual captured native input recipes from
the original page or point relation. The dependency binds the exact frame, graph definition,
source, page and returned row for dispatch, consumption, EOF and original-owner cleanup. It does
not grant another property's comparison permission or satisfy a strict mutation-owner stamp.

There are two separate recipe producers. Observed source operands retain the original native row
value and its qualified transport. Initialized-input recipes retain an actual once-bound command
parameter, including its native facets. An initialized-input echo establishes neither row existence
nor uniqueness. Both producers share the command binder; opaque recipe objects must never reach
an EF model converter as if they were model values. Replaying an input does not rerun a Host codec.

Query construction is not an executed Host-read proof. A canonical Host endpoint purpose may omit
Graph membership filters while retaining its exact declared endpoint, instance/literal scope,
intrinsic EF presence and global filters. Guarded execution must still observe the original ordinary
Host headers and participation proof. Native P checks and zero scalar results cannot replace that
observation. Graph membership continues to apply its Graph source filters.

### Fresh source facts and binary carriers

The immutable model selects required properties; it supplies no runtime physical authority. One
fresh source-column witness under the held native metadata lock covers implicit EF presence,
actual text primary-key comparison domains and finite binary address fields. Consumers borrow that
same witness. A second catalog cache or a catalog query per returned row is not introduced.

MySqlConnector can intentionally report a binary16 field as Guid / CHAR(36). The Graph raw carrier
path requires the original driver schema and fresh BINARY(16) or VARBINARY(16) source facts for the
exact property, source and definition. It reads non-null bytes through original GetBytes; empty
and all-null results still require the genuine schema and source facts. This adapts the raw carrier
without rewriting driver metadata or decoding Guid as bytes. EF model materialization continues to
use the original mapped getter. A driver getter defect remains a distinct dependency limitation;
raw transport qualification does not claim to repair it.

With MySqlConnector 3.0.0, the protected physical kind selects the exact native
header: fixed BINARY(16) reports Guid, while VARBINARY(16) reports byte[]. Both
require matching native schema metadata. A Guid header cannot borrow a variable-binary
source witness. The existing byte[] read path handles variable-binary values without
an additional per-row copy or a second physical-facts lookup.

### Workspace completion and failure provenance

The shared observer can record an original native nonquery completion count before Host result
callbacks. Suppressed execution or a replacement callback count grants no completion fact. The
owner records established ownership before a later callback, cancellation or execution checkpoint
can fail, so independent cleanup can release objects whose creation actually completed.

An ADO-origin exception is not automatically a server-packet error: driver warning callbacks can
throw Host exceptions. A numeric error code alone cannot certify that no effect or ownership was
possible. Unknown completion retains the existing abort/discard contract unless the exact recipe
and independent evidence establish the stronger outcome. Cleanup keeps the original primary
failure and its secondary failures without resetting the native epoch or granting a proof.

A warning callback can rethrow an earlier duplicate-key exception after an installed owner INSERT
actually wrote its row. Codes 1050, 1062 and 1792 therefore do not independently establish absence
of a CREATE or claim effect. Without a genuine completion receipt or independent native absence
evidence, retain the original failure and require Host abort; uncertain temporary creation also
requires native session discard. A preexisting temporary collision is never adopted or dropped.

### Consequences

- Good, because shared producers use one observation and snapshot discipline.
- Good, because Host value conversion is evaluated once per actual parameter binding.
- Good, because ordinary reads avoid the stronger envelope and snapshot allocation path.
- Bad, because opaque or suppressed native execution cannot certify an authoritative observation.
- Bad, because each admitted native scalar carrier requires explicit exact matching semantics.

### Confirmation

Keep actual old/new counterexamples for substituted catalog rows, wrong empty prefixes, synthetic
native equality, in-place binary mutation and a shallow permissive provider comparer. Verify real
native dispatch, exact requested values, complete range consumption, EOF, original EF cleanup,
primary/secondary failure identity, cancellation and balanced execution reservations. Re-run the
Host-save, mutation, marker and maintenance consumers after shared transport changes. Native
qualification remains specific to the tested provider and option combination.

## Pros and Cons of the Options

### Trust the returned EF reader and command's current parameter values

- Good, because it follows the ordinary EF consumption path.
- Bad, because intercepted values can certify a different request or physical object.

### Add separate observers and result checks for each catalog, range and comparison producer

- Good, because each producer can validate its own result shape.
- Bad, because separate correlation, conversion and cleanup rules can drift between consumers.

### Share the native execution observer, immutable expected inputs and original driver projection

- Good, because one qualified execution binds original inputs and original result provenance.
- Bad, because opaque interception requires an explicit conservative failure outcome.

## More Information

This technical decision adds no public trust flag, second observer, automatic privilege grant,
permanent Graph table, implicit transaction or retry. Provider-specific physical table identity,
metadata visibility and installed constraint qualification remain separate qualified obligations.

### Re-evaluation Triggers

- A qualified provider changes parameter conversion, cloning or native reader dispatch behavior.
- A newly supported scalar carrier cannot preserve independent snapshots and exact matching.
- A productive authoritative consumer reads exposed replacement values or bypasses the input seal.

### Decision History

- 2026-10-31: Decision recorded with status proposed.
- 2026-10-31: Recording context: Record the shared native read candidate after actual substitution and parameter controls.
- 2026-10-31: Separate observed and initialized inputs, model decoding, canonical Host proof execution,
  fresh source facts, binary raw transport and workspace failure provenance. Qualification remains
  specific to each actual consumer; unresolved integration does not become accepted by this amendment.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: Reverified the existing primary sources and recorded actual retrieval dates;
  preserved the technical decision and original recording/approval history.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.

- 2026-11-21: The user authorized the Connector 3.0.0 dependency update. Native
  binary qualification now distinguishes fixed and variable binary headers using
  the existing protected physical facts. This compatibility update does not
  accept this proposed record; earlier inputs and approval history are retained.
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

- [Native command binding](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommand.cs).
- [Execution observation](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommandExecutionObservation.cs).
- [Physical ranges and pages](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphPhysicalSource.cs).
- [Common value snapshots](../../src/Doka.EntityFrameworkCore.Graph/Proofs/GraphHostProofValueSnapshots.cs).
- [Native parameter and result tests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphNativePhysicalSourceTests.cs).
- [Native metadata controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphNativeRuntimeFactsOriginTests.cs).

### Sources

- [Connector 3.0.0 binary type selection](https://github.com/mysql-net/MySqlConnector/blob/3.0.0/src/MySqlConnector/Core/TypeMapper.cs) (primary source; retrieved 2026-11-21)
- [EF Core 10.0.14 parameter conversion](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Storage/RelationalTypeMapping.cs#L549) (primary source; retrieved 2026-11-03)
- [EF Core 10.0.14 raw input parameter binding](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Storage/Internal/RawRelationalParameter.cs#L42) (primary source; retrieved 2026-11-03)


- [Connector 2.6.2 original reader and getters](https://github.com/mysql-net/MySqlConnector/blob/775689bb3e1ab55d16171e0795264fa746e364c4/src/MySqlConnector/MySqlDataReader.cs) (primary source; retrieved 2026-11-03)
- [Connector 2.6.2 binary and Guid reader selection](https://github.com/mysql-net/MySqlConnector/blob/775689bb3e1ab55d16171e0795264fa746e364c4/src/MySqlConnector/ColumnReaders/ColumnReader.cs) (primary source; retrieved 2026-11-03)
- [Connector 2.6.2 native column metadata](https://github.com/mysql-net/MySqlConnector/blob/775689bb3e1ab55d16171e0795264fa746e364c4/src/MySqlConnector/MySqlDbColumn.cs) (primary source; retrieved 2026-11-03)
