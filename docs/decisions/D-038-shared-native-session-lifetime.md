---
id: D-038
status: implemented
date: 2026-12-11
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "One native session lease and captured context rental"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-038 -- Share the native lease across captured context rentals

## Context and Problem Statement

Native readers and future save/work consumers need the same context, physical
session, transaction and rental authority. A typed Graph access object must
not be a prerequisite for acquiring that authority. Pooling can reuse a context
object and model for a new rental, and two contexts can share one native
connection. Independent owner tables would permit overlap or let stale cleanup
decrement a new rental's EF open reference.

The shared implementation moves the existing two weak-table gates into one lease
owner. Readonly rental/read adapters preserve strict read validation. Native
callback reentry additionally needs a precise close/disposal contract: an
interceptor can call back before EF publishes its close Task or while that Task
is still incomplete. This record accepts the shared mechanism without extending
DbContext thread safety. Current read, write, bootstrap and Host-save consumers
have their own tests.

## Decision Drivers

- Share one operation gate per context and native connection object across
  readers and native consumers, without a second registry or queue.
- Preserve the Host transaction, its connection ownership and outer commit/
  retry authority; compensate only Graph's acquired open reference.
- Detect pool return/disposal and changed native identity before dependent work
  or cleanup can touch a replacement rental.
- Keep ordinary reads strict while separating compatible native transaction
  authority from ownership-only close compensation.
- Reject lifecycle self-await and false early completion without blocking a
  callback on its own unfinished close.
- Preserve the real NestedSet IDatabase owner in the isolated native profile.

## Considered Options

- One shared lease with readonly rental and read adapters
- Independent native leases per consumer

## Decision Outcome

Chosen option: "One shared lease with readonly rental and read adapters", because
one owner can enforce the captured rental, physical gates and exact EF open
reference while each consumer applies its required transaction validation.

The existing implementation realizes this proposed foundation. Source-design
review is separate from explicit user acceptance; complete save coordination and
mutation atomicity retain their operation/provider confirmation. It supplements the subjects of
[D-030](D-030-native-structural-reads-and-host-view-ownership.md) and
[D-031](D-031-typed-worksets-and-session-lifetimes.md) without replacing their
complete-operation obligations.

### Consequences

- Good, because reads and untyped native lease acquisition share the same two
  existing context/connection weak-table authorities.
- Good, because one close/disposal owner can preserve the Host's open count
  and prevent stale-rental compensation from closing its successor.
- Good, because readonly adapters point to the same idempotent owner instead
  of introducing another owning read-scope object.
- Bad, because strict read, native transaction and ownership-only cleanup
  validation have different meanings and must remain separately tested.
- Bad, because the close state machine must account for synchronous startup,
  published pending Tasks, callbacks, failures and disposal-first reentry.
- Bad, because lifecycle calls remain serialized and DbContext work remains
  nonconcurrent; interlocked gates are not general thread-safety permission.
- Bad, because leases, gates, sessions and asynchronous work still have memory
  and maintenance cost; no measured total heap or CPU advantage is established.

### Confirmation

[GraphSessionLeaseTests](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphSessionLeaseTests.cs)
exercise untyped acquisition, both shared gates, one open reference, compatible
native wrappers versus strict reads, expected-transaction rejection before IO,
open compensation, independent cleanup errors, stale rentals and default
adapters. Native interceptors control close startup and published asynchronous
callbacks; they assert immediate rejection, held gates and later reuse without
a CPU/wallclock threshold. Disposal-first reentry remains an empty no-op while
the original owner completes cleanup.

On 2026-10-30 restoring only the previous lease implementation caused all four
asynchronous explicit-close reentry controls to fail their immediate-completion
assertion after a warning/error-free build. The fixed implementation passed
those four and the separately filtered 22-case lease run on MariaDB 12.3.3.
That regression comparison does not count the old failures as successful
native product executions.

The separately composed 408-input foundation then built seven projects with zero
warnings/errors and passed Core 58,041, common EF 187, main native 1,669 and
coexistence eight, with zero failures/skips. It retained the previous qualified
model implementation; active adjacency/model changes were excluded. The main
10.6.2 and isolated 10.6.3 provider profiles were run separately. The current
whole product still needs one complete integrated gate.

The real NestedSet baseline runs both native registration orders on all four
pinned MariaDB patches. It verifies NestedSetRelationalDatabase still owns
IDatabase, real generated root/child keys and persisted literal bounds/depth/
positions, plus ordinary positive and negative Graph reads. It does not select
Graph's optional proof/save coordination. First-save guards, Graph generated
output capture, tracked Parent/sort changes, rollback, pool/external-provider
composition and complete proof maintenance remain required consumers/tests.

## Pros and Cons of the Options

### One shared lease with readonly rental and read adapters

- Good, because context and physical-connection overlap cannot be bypassed by
  choosing another consumer or typed access path.
- Good, because one original-rental guard owns compensation and one disposal
  finally releases the same acquired gates.
- Bad, because a defect in that shared owner affects all consumers and needs
  deterministic native lifecycle regressions before reuse.
- Bad, because value adapters do not remove session/gate/task costs or make
  copied values independent owners.

### Independent native leases per consumer

- Good, because a first reader can keep a locally compact protocol without
  depending on future writer/save handoffs.
- Good, because distinct protocols can initially describe their own stricter
  validation and cleanup conditions directly.
- Bad, because separate weak tables permit inconsistent context/connection
  ownership or duplicate close compensation on the same borrowed resource.
- Bad, because copying rental checks and open-reference state machines creates
  multiple authorities whose failure/reentry behavior can diverge.
- Bad, because local success cannot establish the complete shared Host boundary
  required by readers, worksets, writers and save integration.

## More Information

GraphContextRental captures the borrowed context, full DbContextId and actual
model. Validation checks both the full rental identity and the context's actual
Model access, including disposal. A default rental rejects work. GraphBinding
delegates to that same readonly value rather than keeping another independent
lifetime rule.

MySqlGraphSessionLease owns the existing ConditionalWeakTable entries keyed
by DbContext and native DbConnection. Acquisition uses the original expected
transaction, acquires both gates, takes one EF open reference and captures the
native connection/thread/database and transaction facts. Overlap rejects before
another operation is queued. Open failure compensates acquired state and
preserves independent cleanup objects under the current read failure policy.

MySqlGraphReadScope is a readonly adapter over the owner. Its default value
rejects work and has nothing to dispose. Normal reads require the original EF
transaction wrapper as well as rental, model, connection, database and physical
thread identity. Native transaction validation can separately accept another
compatible EF wrapper over the same actual native transaction. Ownership-only
close compensation checks the original rental, connection/open state and
server thread; it must not close/decrement a replacement rental. None of these
checks relaxes ordinary command/workset validation or chooses a Host read view.

Explicit CloseOpenReferenceAsync closes only the acquired EF reference and
retains both gates for final owner completion. Before calling EF CloseAsync the
owner marks close startup; a host interceptor can run before EF returns its
Task. Both that startup interval and a published incomplete Task reject another
close/disposal immediately without setting disposal ownership or releasing
gates. Otherwise a callback could await the close that is awaiting the callback.
Completed explicit-close outcomes may be reused without a second close attempt.

DisposeAsync first validates serialized access, takes disposal ownership before
awaiting and releases both gates in its finally. Reentrant disposal after that
ownership is set is an idempotent no-op. It does not wait for or prove completion
of the first disposal; the original caller must await it. Failure does not
authorize a later retry against a new rental. There is no AsyncLocal, added
operation queue or arbitrary concurrent lifecycle guarantee.

The existing MySqlGraphSession still owns runtime/read facts and operation
resources. Changing adapter representation does not establish zero additional
total heap, measured layout or CPU performance. Review must include live lease/
gate/session objects, weak-table lifetime, async tasks and actual callback work.
Maintaining one authority reduces semantic duplication; the distinct validation
profiles and close states remain real review/test obligations.

Productive mutation scopes consume raw lease failure facts and the outer
boundary publishes [D-037](D-037-common-failures-and-boundary-metadata.md)
metadata after required cleanup. Read acquisition can also aggregate
primary/cleanup errors. Original/adjacency/maps/proof atomicity, guarded
bootstrap, retained generations, Host proof lineage and generated output capture
retain their own actual consumers and tests.

### Re-evaluation Triggers

- A productive writer/bootstrap/save consumer begins using the shared lease;
  qualify its complete Host/rollback/proof boundary before effects.
- A provider/EF/driver change alters open counts, callback Task publication,
  transaction-wrapper compatibility or pooled rental behavior.
- A callback can self-await, publish false completion, unlock early or cause
  stale cleanup to decrement a replacement rental.
- The actual NestedSet IDatabase owner or either registration order is lost.
- A genuinely concurrent consumer requires a new protocol; do not infer it
  from the current interlocked overlap gates or idempotent disposal.

### Configured projection is separate from native lease authority

The [shared configured-route cache](../../src/Doka.EntityFrameworkCore.Graph/Storage/GraphConnectionConfigurationCache.cs)
reduces repeated parsing without becoming a session/transaction authority. Its
weak connection key and weak reference to the exact configuration string do not
extend connection or credential lifetime. Only an allowlisted nonsecret
projection is retained. Captured native lease/database checks remain fresh;
configuration memoization does not prove a current rental, physical session,
transaction, object incarnation or native database.

### Decision History

- 2026-10-30: Decision recorded with status proposed.
- 2026-10-30: Recorded the shared-owner source, deterministic old/fixed asynchronous-close comparison and composed foundation/NestedSet baseline; full productive consumers and integrated model qualification remain pending.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Separated weak configured-route projection lifetime from fresh native lease and transaction authority.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.

- 2026-11-19: Updated current image-catalog source references without changing approval or native
  behavior.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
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
- 2026-11-29: Pointed the evidence references to the tests and the CI and release
  runs instead of the repository evidence ledger, which is no longer kept; the
  decision is unchanged.
- 2026-12-11: The image catalog reference points to `docker/compose.yml`, which
  replaced `docker/database-images.Dockerfile` under D-077.

### Implementation References

- [Captured rental](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphContextRental.cs) and [binding delegation](../../src/Doka.EntityFrameworkCore.Graph/Access/GraphBinding.cs).
- [Shared native lease](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphSessionLease.cs), [readonly read adapter](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphReadScope.cs) and [existing session owner](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphSession.cs).
- [Native lease lifecycle controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphSessionLeaseTests.cs), [read-view controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphReadScopeTests.cs) and [session cleanup controls](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Storage/GraphSessionCleanupTests.cs).
- [Real coexistence test](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests/Coexistence/GraphNestedSetCoexistenceTests.cs), [context](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests/Coexistence/GraphNestedSetCoexistenceContext.cs) and [isolated package profile](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests/Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests.csproj).
- [Shared server/database fixture](../../tests/Shared/MySql/GraphDatabaseFixture.cs) and [pinned image catalog](../../docker/compose.yml).
- Current productive integration is the TRX results of the CI and release runs; the historical baseline read/package profile alone does not qualify later source.

### Sources

- [Microsoft EF Core 10: DbContext.ContextId includes pool lease identity](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.dbcontext.contextid?view=efcore-10.0) (primary source; retrieved 2026-10-30)
- [Microsoft EF Core: await calls and avoid DbContext threading overlap](https://learn.microsoft.com/en-us/ef/core/dbcontext-configuration/#avoiding-dbcontext-threading-issues) (primary source; retrieved 2026-10-30)
- [Microsoft .NET 10: ConditionalWeakTable key lifetime](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.compilerservices.conditionalweaktable-2?view=net-10.0) (primary source; retrieved 2026-10-30)
- [Microsoft EF Core 10: RelationalConnection.OpenAsync](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.storage.relationalconnection.openasync?view=efcore-10.0) (primary source; retrieved 2026-10-30)
- [Microsoft EF Core 10: RelationalConnection.CloseAsync](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.storage.relationalconnection.closeasync?view=efcore-10.0) (primary source; retrieved 2026-10-30)
