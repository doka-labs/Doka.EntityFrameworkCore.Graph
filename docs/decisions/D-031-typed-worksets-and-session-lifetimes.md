---
id: D-031
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Typed database frontier/visited worksets, predeclared EF rows and temporary/installed ownership"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-031 -- Keep typed structural worksets within the borrowed host session

## Context and Problem Statement

Structural reachability needs a finite visited set and a frontier whose
candidates can be examined under the shared work and retained-state rules.
For qualified native execution that state must reside productively in the
database, without loading an entire host graph into memory. Ordinary EF
source filters must still participate when workspace rows select host nodes
or edges.

This decision specifies one concrete internal workset protocol and two real
storage implementations. It builds on the host-view/session boundary in
[D-030](D-030-native-structural-reads-and-host-view-ownership.md) and preserves
the model/schema ownership contracts in
[D-027](D-027-model-index-ownership-and-schema-reconciliation.md) and
[D-028](D-028-runtime-and-generated-graph-model-metadata.md). The current
protocol and model declarations do not prove productive native execution.

## Decision Drivers

- Keep distinct visited identity and current/next frontier roles in the DB.
- Preserve typed native components, converters, facets and equality.
- Compose workspace roots with the ordinary filtered host query pipeline.
- Keep all operation state under one scope, transaction and physical session.
- Prefer temporary storage while allowing explicitly installed workspace tables.
- Account for DB rows, bounded projections, pending candidates and helpers.
- Clean every owned object/row without committing or repurposing host work.

## Considered Options

- One typed workset protocol with temporary default and explicit installed storage
- Copy graph populations into process-owned collections
- Require installed shared work tables for every graph mapping

## Decision Outcome

Chosen option: "One typed workset protocol with temporary default and explicit installed storage", because
it supports actual DB frontier/visited execution without making permanent
workspace schema a prerequisite for every host model.

Use distinct `Visited`, `Current` and `Next` roles. Seed an admitted stored
canonical node, read bounded closed-reader portions of Current, add a newly
visited identity coherently to Visited and Next, then consume Current and
exchange role bindings without rename or `TRUNCATE`. Visited uniqueness never
contains the changing round/depth. Keep a frontier portion's continuation
until all its required candidates have been examined.

Declare private narrow EF row shapes before model finalization. Actual named
shared `Dictionary<string, object>` roots are acceptable internal metadata
with fixed, typed properties; they do not expose a public dynamic graph API.
Use mapped `FromSqlRaw` roots and ordinary EF joins to the real filtered host
roots. Do not use ad-hoc unmapped DTOs, mutate runtime metadata, or export
source SQL. Header, canonical-node and any physical-address shapes belong
to the same predeclared model contract.

### Consequences

- Good, because one coordinator can consume both stores through the same
  frontier and visited semantics instead of competing algorithms.
- Good, because temporary workspaces avoid permanent schema for the ordinary
  mapping while installed workspaces remain an explicit host choice.
- Good, because typed row metadata retains native equality and converter
  contracts and can participate in generated-model qualification.
- Bad, because workspace DDL/DML has engine, permission, transaction and
  cleanup prerequisites beyond an ordinary source SELECT.
- Bad, because DB state and temporary in-process ownership both consume the
  declared state norm and must not be omitted or counted twice.

### Confirmation

The native suite passed 227/227 on MariaDB 12.3.3 and 908/908 across all
four pinned versions on 2026-10-29, with zero failures/skips. All six
projects built in Release with zero warnings/errors. Only three native test
files changed; production/EF source stayed unchanged. Earlier EF 151-case
and core 56,589-case runs are retained baselines, not rerun here. Selected
temporary and composite installed reachability profiles now execute real
worksets and the round coordinator, with observed route commands and
independent forward/reverse literal expectations plus the direct reference.
The defined wide/deep profile also compares selected recursive, temporary and
installed routes with independent literal expectations and the direct
reference; its graph has 259 nodes, 262 edges and a checked 66-edge witness.

Required confirmation runs the actual native test project with
`DOKA_GRAPH_TEST_TARGET=all-mariadb dotnet test tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Doka.EntityFrameworkCore.Graph.MySql.Tests.csproj --configuration Release`.
Temporary controls exercise distinct Visited/Current/Next state, bounded
batch insertion and new-identity counts, closed portions before role exchange,
native case/accent and selected latin1 binary equality, stable FromSql SQL
shape and zero-capacity duplicate/EOF decisions. A complete helper UTF8 PK
that exceeds the actual budget rejects before CREATE. Collision ownership,
no implicit host commit, direct internal workset cancellation cleanup,
pooled-session role cleanup
and unknown post-CREATE completion are exercised; the latter reports required
host abort and session discard rather than a usable answer.

Installed controls exercise complete scope/operation isolation and owned-row
deletion, host rollback/physical disconnect without committed orphan rows,
missing-transaction rejection before DML, actual PK drift, unknown owner-INSERT
completion and external owner deletion with truthful host-abort disposition.
They do not establish every concurrent ownership or process-failure sequence.

The two model profiles inspect actual schema, compile/restore snapshots,
compare migration differences and execute ordinary and generated `UseModel`
queries. Query-only rows have no physical table/view; installed tables appear
only when configured. Additional convention controls preserve host converters
while private OperationId, sequence and header fields keep native types,
including numeric sequence order and header decoding independent of a host
boolean converter.

Additional native controls now exercise overlap rejection, controlled elapsed
IO and held-batch pauses, charged rejected/duplicate candidates and early
positive public reachability cleanup for both stores. A required cleanup
failure prevents an early positive from escaping as success. READ ONLY CTE
reads remain usable, while temporary/installed workspace attempts return
native 1792 without upgrading or committing the host transaction. The known
installed owner-INSERT rejection establishes no owner was claimed; unknown
completion retains its distinct host-abort contract.

Two global-converter parity cases compile/restore a snapshot and execute a
real generated UseModel with host long/bool/Guid converters while private
Header, OperationId and Sequence retain native types. Physical identity
controls verify latin1 binary property semantics under utf8mb4 model defaults
and installed column-collation drift against actual source columns before
owner claim. Effective charset width comes from the qualified native column
when explicit collation overrides defaults, rather than guessing it from a
collation name. Installed preflight compares native column representation as
well as keys/FKs.

Current frontier continuation holds one counted last native position ordered
by Current.Sequence and the complete physical edge key. Consumed edge Address
roots are predeclared and composed with ordinary filtered EF queries; arbitrary
unqualified codecs retain OFFSET. The thirteen native continuation cases check
order, exact EOF/charges, tight-cap boundaries and released ownership. Plan diagnostics still show
residual filters/extra lookups for some profiles, so no universal scan-cost
or full-footprint advantage follows.

These controls cover the defined native profiles, not every permission,
codec, collision or failure combination. No autocommit installed path, hidden
transaction restart or host commit substitutes for the unchanged host unit.
The proposed technical design still requires human architecture review;
other contracts and full footprint comparisons remain separately qualified.

Two added cases pause the same running temporary/installed search after an
actual B admission/Visited insertion and closed reader/warning boundary,
interleave a separately committed A-to-B replacement by B-to-C, then resume
that search to its expected false answer. Seven public exploration cases
preserve cancellation or the same native READ ONLY 1792 failure after closed
admission or successful helper claim, with only owned cleanup and no host
commit/rollback. These include Explore, ExploreFind and ExploreShortest at
the tested admission boundary.

Five continuation cases verify direct retained caps 8/9, frontier 17/18 and
replacement denial for an actual one-record address owner. The old native
position remains effective after denial and is released on disposal. The
lower caps deny unreserved next work; sufficient caps complete with exact
charges and zero ownership after cleanup. These specific native controls do
not qualify every possible interleaving or cap setting.

## Pros and Cons of the Options

### One typed workset protocol with temporary default and explicit installed storage

- Good, because native state storage can vary without changing visited,
  frontier, admission or completion semantics.
- Good, because predeclared rows preserve normal EF joins and model lifetimes.
- Bad, because two actual stores need equivalent isolation, state accounting,
  cleanup and native acceptance evidence.

### Copy graph populations into process-owned collections

- Good, because CLR collections can reuse the existing core search structures
  without workspace permissions or DDL.
- Bad, because a complete host graph copy defeats bounded native reading and
  duplicates state that the DB is meant to own.
- Bad, because CLR equality and copied predicates cannot prove native source
  identity or current-context participation.

### Require installed shared work tables for every graph mapping

- Good, because normal migrations can create predictable tables and indexes
  before any query begins.
- Bad, because every host must adopt permanent workspace schema even when
  temporary storage satisfies its operation.
- Bad, because shared tables still require unique operation ownership,
  transactional cleanup and native identity qualification.

## More Information

Each workspace identity contains the full native graph scope and canonical
node tuple; pair variants also contain origin identity. Temporary Visited,
Current and Next roles need complete native identity primary keys and the
actual continuation access path. Installed roles additionally bind a uniquely
claimed OperationId and complete scope, or a proven equivalent uniquely bound
owner scope. Their operation owner and role relationships are normal EF
migration metadata. Components retain native type, converter, precision,
scale, nullability, character set and collation. No serialized key/hash or
prefix-truncated index substitutes for identity.

The default temporary implementation creates, uses, consumes and drops its
own InnoDB worksets on the same leased physical session. Define required
indexes in `CREATE TEMPORARY TABLE`; qualify transactional behavior on each
engine profile. Collision-safe names or fixed private names are permissible
only with proven exclusive ownership and unconditional CREATE success.
Never adopt a table through `IF NOT EXISTS`, reuse stale pooled state or
change host connection-reset options. This private workspace DDL is distinct
from access-time creation of permanent graph storage.

Installed storage is selected by explicit mapping of table/schema names,
not a user algorithm enum or a dormant flag. Claim the operation owner before
dependent work. Creation, use and row deletion stay inside the compatible
host transaction; cleanup precedes its successful commit. Process death is
covered by rollback. Between-step commits, autocommit installed operation
rows and an orphan sweeper are outside this contract.

A source `INSERT ... SELECT` or `CREATE ... SELECT` is not presumed to read
the same view as ordinary SELECT. The reference transfer is a narrow ordinary
EF snapshot SELECT followed by bounded mapped-parameter insertion into the
private workspace. Set-oriented workset-to-workset DML touches only owned,
isolated rows. A faster host-source DML path requires separate actual
engine/version/configuration proof before qualification.

Reserve retained ownership before EF can materialize rows. Charge candidates
before admission removes rejected or duplicate transitions. Current portions,
pending raw/projection rows, helper ownership and all DB role rows count
under the shared norm; aliases do not count twice. A zero remaining capacity
may prove nonmaterializing EOF but cannot construct an unreserved candidate.
A server `LIMIT` bounds returned rows rather than physical scans. Boolean
execution allocates no path predecessor state.

Attempt all owned cleanup with an uncanceled cleanup token and bounded
native cleanup behavior. Release the session lease only after workspace,
reader and helper cleanup. Lost session identity invalidates dependent work;
there is no public resume. Preserve original failures alongside cleanup
failures and report required host abort/discard when safe continuation is
not established. Graph does not dispose the host connection or clear
unrelated pools to disguise an uncertain cleanup state.

### Re-evaluation Triggers

- Native tests show temporary DDL or source DML violates the required read view.
- A supported key cannot retain its native equality in typed workspace rows.
- Installed cleanup cannot complete within the unchanged host transaction.
- Runtime/snapshot/compiled metadata adds phantom permanent schema or drifts.
- A bounded frontier/budget probe reveals retained rows outside the state norm.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recorded the three-role protocol, typed model rows and both
  storage ownership contracts; productive execution and native confirmation
  remain pending.
- 2026-10-29: Distinguished the completed direct-route native tests from
  still-pending productive workset/model and round-coordinator confirmation.
- 2026-10-29: Confirmed productive temporary/composite installed profiles,
  selected native workspace/fault boundaries and actual schema/snapshot/
  generated-model execution on all four MariaDB versions. Broad/deep parity
  and the remaining ownership/environment combinations remain unqualified.
- 2026-10-29: Confirmed the wide/deep three-route profile, overlap/elapsed/
  early-positive/READ ONLY controls, native continuation and global-converter/
  physical-column parity in the 213-case-per-engine run. Retained proposal
  status and separate whole-footprint/comprehensive-contract obligations.
- 2026-10-29: Confirmed same-running-search temporary/installed view controls,
  public exploration cancellation/native failure and tight position ownership
  in the 227-case-per-engine native run. No production or EF source changed;
  the prior EF/core execution evidence was retained rather than rerun.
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

- [Workset protocol and bounded portion](../../src/Doka.EntityFrameworkCore.Graph/Worksets/GraphWorkset.cs),
  [descriptor](../../src/Doka.EntityFrameworkCore.Graph/Worksets/GraphWorksetDescriptor.cs)
  and [model convention](../../src/Doka.EntityFrameworkCore.Graph/Worksets/GraphWorksetModelConvention.cs)
  are consumed by the tested native profiles above.
- [Installed mapping declaration](../../src/Doka.EntityFrameworkCore.Graph/Worksets/GraphWorksetDeclaration.cs)
  and [mapping extension](../../src/Doka.EntityFrameworkCore.Graph/Worksets/GraphWorksetMappingExtensions.cs).
- [Native session](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphSession.cs)
  and [borrowed read lease](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphReadScope.cs)
  provide the operation ownership seam.
- [Temporary store](../../src/Doka.EntityFrameworkCore.Graph.MySql/Worksets/MySqlGraphTemporaryWorkset.cs),
  [installed store](../../src/Doka.EntityFrameworkCore.Graph.MySql/Worksets/MySqlGraphInstalledWorkset.cs),
  [workset query composition](../../src/Doka.EntityFrameworkCore.Graph.MySql/Worksets/MySqlGraphWorksetQuery.cs)
  and [round coordinator](../../src/Doka.EntityFrameworkCore.Graph/Reachability/GraphRelationalReachability.cs).
- [Temporary acceptance](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Worksets/GraphTemporaryWorksetTests.cs),
  [installed acceptance](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Worksets/GraphInstalledWorksetTests.cs),
  [native model parity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mapping/GraphWorksetModelTests.cs)
  and [operational convention controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mapping/GraphWorksetConventionTests.cs)
  establish the bounded executed scope.
- [Global-converter model parity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mapping/GraphWorksetConventionParityTests.cs),
  [actual workspace identity](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Worksets/GraphWorksetPhysicalIdentityTests.cs),
  [native physical preflight](../../src/Doka.EntityFrameworkCore.Graph.MySql/Worksets/MySqlGraphWorksetModelPolicy.cs)
  and [continuation controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphNativeContinuationTests.cs)
  cover the added charset, generated-model and position-ownership profiles.
- [D-032](D-032-native-reachability-path-qualification.md) defines the
  productive structural consumer and fail-closed route selection.

### Sources

- [Microsoft keyless entity types](https://learn.microsoft.com/en-us/ef/core/modeling/keyless-entity-types) (primary source; retrieved 2026-10-29)
- [Microsoft mapped SQL roots and composition](https://learn.microsoft.com/en-us/ef/core/querying/sql-queries) (primary source; retrieved 2026-10-29)
- [EF Core 10.0.14 scalar versus ad-hoc SQL query metadata](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore.Relational/Extensions/RelationalDatabaseFacadeExtensions.cs) (primary source; retrieved 2026-10-29)
- [EF Core 10.0.14 ad-hoc metadata cache](https://github.com/dotnet/efcore/blob/4c96c90aa32d1d339911d82609f80200248c64f1/src/EFCore/Metadata/AdHocMapper.cs) (primary source; retrieved 2026-10-29)
- [MariaDB temporary table and CREATE TABLE contract](https://mariadb.com/docs/server/reference/sql-statements/data-definition/create/create-table) (primary source; retrieved 2026-10-29)
