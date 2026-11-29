# Explicit online rebuilding

Online rebuilding is separately selected in the adjacency mapping:

```csharp
graph.Adjacency(storage => storage.ToTables("MembershipAdjacency").EnableOnlineRebuild());
```

Apply the resulting model through the Host's normal migrations. This option
adds durable online ownership/progress columns; normal graph mappings do
not acquire these columns. An existing complete active adjacency generation
is a prerequisite. Online rebuilding does not silently initialize a missing
guard by using the write-paused procedure.

The Host executes and commits every bounded phase:

```csharp
await callerGraph.Maintenance().RebuildOnlineAsync(async (phase, cancellation) =>
{
    await using var host = CreateHostContext();
    await using var transaction = await host.Database.BeginTransactionAsync(
        phase.RequiredIsolation, cancellation);

    await phase.ExecuteAsync(host.Graph<MembershipGraph>().InGraph(tenant).Structural(), cancellation);
    await transaction.CommitAsync(cancellation);
}, cancellationToken);
```

The caller binding is outside a Host transaction. Phase contexts may instead
be reused after completing each transaction. The complete definition, store
and graph identity must match. Do not catch a failed `ExecuteAsync` and
return as though the phase succeeded. The phase remembers that failure and
the outer operation still propagates it.

The normal sequence is `PrepareCapture`, one or more bounded `Build`
phases, `Activate`, then one or more bounded `Cleanup` phases. Each supplied
phase object runs only once. Ordinary
Graph mutations and coordinated Host saves continue maintaining the complete
active relation and the captured partial target. A build fills current
missing owners; it does not replay a stale snapshot. The final activation
validates complete coverage under its native writer barrier.

A build phase copies at most 64 current owners. This bounds copied rows and
application buffers; it does not bound rows examined by the database. The
missing-owner anti-join can revisit already copied rows. MySQL/MariaDB also
acquires the native scoped source evidence used by its current-read owner;
that acquisition can read and lock more rows than the copy batch. Final
activation validates the complete target under a stronger barrier. Include
these scans, locks and concurrent target-write amplification when planning
maintenance; online does not mean lock-free or constant-cost phases.

Each normal cleanup phase deletes at most 64 obsolete private physical rows,
including generation records, in dependency order. Its first committed partial
delete also withdraws obsolete generations from complete writer ownership;
ordinary Graph writes and coordinated Host saves maintain the active complete
replacement between cleanup commits. A later cleanup resumes from remaining
native rows. This limit bounds deleted rows and retained input, rather than
database rows examined or lock coverage. Abort compensation for an inactive
capture retains its complete-clear rollback boundary and does not share this
normal-cleanup batch limit.
Structural writes also withdraw obsolete foreign-key dependencies before
authoritative DML. A protected node retirement can remove the obsolete scope's
original dependencies to cover physical cascades even when their arcs were
already cleaned. Such a mutation can remove more obsolete rows than one
cleanup phase; active complete coverage is still maintained atomically.

Context-dependent source eligibility can describe different populations in
compatible Host contexts. Reads whose actual eligibility inputs are late-bound
use authoritative sources instead of assuming a stored generation contains
that population. Activation validates every retained complete generation as
well as the target under the phase context. A different population cannot
silently replace or invalidate the invoking context's complete generation.
Filter-free mappings need no additional command preparation. Static native
filters can continue using adjacency. For filtered sources, Graph prepares
the actual eligibility projection and examines native runtime inputs after
preparation; this executes no SQL and retains no contextual parameter values
afterward. A contextual or unproved eligibility shape uses the direct source
for that operation, including set, page, weighted-path and journey queries.

Graph observes the durable committed transition after the runner returns.
A returned callback, local savepoint release or rolled-back transaction is
not a committed phase. Graph never commits, retries, calls `SaveChanges`
or turns an unsupported online request into a write-paused rebuild.

After an interruption, `InspectOnlineRebuildAsync(cancellationToken)` reads current recovery
facts without changing state. `RecoverOnlineRebuildAsync(runHostPhase, cancellationToken)`
explicitly aborts incomplete capture or completes cleanup after proved
activation. It adopts current durable ownership internally; no public job
handle or replayable phase object is exposed.

Inspect the original exception through `GraphFailures.Inspect(exception)`.
Its `OnlineRebuild` facts distinguish the failed phase, tri-state committed
activation and independent recovery requirement. `Unknown` grants no
safe cleanup permission. A cleanup failure can leave a valid active
replacement with remaining recovery required. Phase rollback does not undo
earlier Host commits. Required recovery is not suppressed solely because
the forward cancellation token expired.

[D-059](../decisions/D-059-online-rebuild-capture-set.md) describes the exact
capture representation, admission boundary and re-evaluation conditions.
Consult the provider qualification matrix for actual native evidence;
an implemented adapter is not by itself runtime qualification.
