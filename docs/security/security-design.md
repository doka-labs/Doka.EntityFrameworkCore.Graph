# Security design

## Security objectives

1. A request input cannot change the SQL that Graph sends, read or write rows
   outside the query or graph it belongs to, or use more time and memory than
   the budgets of the call allow.
2. An exact answer is either complete and proved or reported as a failure;
   an incomplete search is never presented as a complete one.
3. Graph changes the database of the application only inside the transaction
   the application owns, and reports after a failure whether that transaction
   can continue.
4. Diagnostics do not disclose keys, values or mapped names of the
   application.
5. A package on nuget.org is the package that the release workflow built from
   the signed tag.

## Assets

- The rows of the application database that graphs read and write, and the
  Graph-owned tables and the triggers of an optional change journal that the
  migrations of the application add.
- The isolation between graph instances and tenants of one database.
- The availability of the application process and the database: time,
  memory, connections and locks.
- The integrity of the published packages.

## Trust boundaries

```mermaid
flowchart LR
  accTitle: Trust boundaries of Doka.EntityFrameworkCore.Graph
  accDescr: Request inputs and graph data enter Graph; the application configures it and owns the transaction in which Graph runs native SQL; diagnostics leave to the telemetry of the application; packages reach the application from nuget.org.
  client["Clients of the application"]
  app["Application: EF Core model, graph definitions, options"]
  graph["Doka.EntityFrameworkCore.Graph and its adapters"]
  db[("Application database in the Host transaction")]
  telemetry["Telemetry of the application"]
  nuget["nuget.org package"]
  client -- "B2 request inputs" --> app
  app -- "B2 request inputs, B3 configuration" --> graph
  db -- "B1 graph data" --> graph
  graph -- "B4 native execution" --> db
  graph -- "B5 diagnostics" --> telemetry
  nuget -- "B6 package supply" --> app
```

- **B1 graph data:** node and edge rows, costs, validity and recurrence data
  of the application database. They may be written by users, so their shape
  is not trusted: cycles, high degrees and large graphs are expected.
- **B2 request inputs:** references, keys, filter expressions, budgets, page
  positions and version proofs. Positions and proofs are exported to clients
  and come back from them, so their bytes are untrusted.
- **B3 configuration:** the EF Core model, graph definitions, Host options and
  registered services of the application; trusted, but checked when the model
  is qualified.
- **B4 native execution:** the SQL and parameters Graph sends through the
  connection and transaction of the application, the temporary or installed
  working tables it uses, and the triggers of an installed change journal.
- **B5 diagnostics:** activities and metrics of the
  [diagnostic contract](../guides/diagnostics.md).
- **B6 package supply:** the packages and their dependencies that the
  application restores.

## Threats and controls

### SQL injection through request inputs

**Threat.** A key, filter value or name from a client becomes part of the SQL
text, so that the client changes the statement.

**Controls.** Graph translates filters through EF Core, which binds captured
values as parameters; its own commands bind every value through the type
mapping of the provider, and names come from the EF Core model and pass
through the provider's identifier quoting
([MySqlGraphCommand.cs](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommand.cs)).
A filter that EF Core cannot translate fails instead of running on the client
([D-030](../decisions/D-030-native-structural-reads-and-host-view-ownership.md)).

**Residual risk.** Raw SQL that the application itself adds to its model or
queries is its responsibility.

### Crafted page positions and version proofs

**Threat.** A client changes an exported page position or version proof to
read another graph, skip filters, or overwrite a newer version.

**Controls.** An imported position is parsed only up to a size limit and
checked against its envelope, version, order components and the binding of
the query that imports it; a version proof is checked against its envelope,
role and store. A failed check ends the call with `InvalidPosition` or
`InvalidVersionProof` before any database command
([D-050](../decisions/D-050-public-relational-set-results.md),
[D-051](../decisions/D-051-public-atomic-mutations-and-effects.md)). A
position only resumes the query that accepts it, including its filters.

**Residual risk.** Positions and proofs are not signed: a client can replay
one it legitimately holds, within the query it was issued for.

### Exhaustion through large or hostile graphs

**Threat.** A graph with many nodes, high degrees or cycles makes a search run
for a long time, hold much memory or keep locks.

**Controls.** Every search runs in one execution scope with the optional
limits `MaxElapsedTime`, `MaxExaminedTransitions` and `MaxRetainedSearchStates`
of `GraphQueryOptions`; work is charged before it
is done, and an exhausted exact search fails with `BudgetExceeded` while an
exploratory search returns a partial result
([D-019](../decisions/D-019-shared-search-budget-execution.md),
[GraphExecutionScope.cs](../../src/Doka.Graph/Execution/GraphExecutionScope.cs)).
Native reads use bounded batches and close their readers before dependent
work ([D-021](../decisions/D-021-structural-traversal-and-read-ownership.md)).

**Residual risk.** Budgets have no default; a call without limits uses what
its graph needs.

### Incomplete answers taken as complete

**Threat.** A search that stops at a budget or a failure returns a false
"no route", a short page or a wrong count that the application trusts.

**Controls.** Results distinguish a proved answer, a partial exploratory
answer and a failure; a page never claims completeness it has not proved, and
cleanup failures stay failures
([errors guide](../guides/errors.md#budgets)).

**Residual risk.** None known for exact calls; exploratory calls are partial
by contract.

### Changes outside the transaction of the application

**Threat.** Graph commits, rolls back or replaces the transaction, so that
changes become visible or are lost without the application deciding it.

**Controls.** Writes require the active, compatible transaction of the
application and start none; Graph never commits it. A failed write rolls back
only its own protected scope and attaches the resulting state, from
`NoRollbackNeededHostUsable` to `Unknown`
([errors guide](../guides/errors.md#state-after-a-failed-write),
[D-044](../decisions/D-044-native-protection-before-savepoint.md)).

**Residual risk.** `Unknown` means the outcome is not known; the application
decides how to continue.

### A save check of the application is skipped

**Threat.** An application or library checks what a save writes, for example
an approved write set, and a replaced EF Core command service sends commands
without that check.

**Controls.** Graph calls every `IGraphSaveCommandsInterceptor` once before the
first command of a save and before every command batch with the entries of
that batch. While one is registered, Graph rejects every save whose command
services are replaced or wrapped, also on a model without a graph
([architecture](../architecture.md#checking-the-commands-of-a-save)).

**Residual risk.** Code that runs during the save can change the state of an
entry after EF Core built its command; the check judges an entry by being in
the batch.

### Disclosure through diagnostics

**Threat.** Keys, values or names of the model appear in traces or metrics
that operators or a telemetry vendor can read.

**Controls.** Activity names, tags and metric dimensions come from fixed
vocabularies; no category is taken from a mapped name, an identity or an
application value ([diagnostics guide](../guides/diagnostics.md#metrics-and-dimensions),
[GraphOperationDiagnostics.cs](../../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphOperationDiagnostics.cs)).

**Residual risk.** EF Core and provider logging, which can include SQL and
parameter values, is configured by the application.

### Tampered packages

**Threat.** A package on nuget.org differs from the reviewed source.

**Controls.** Releases come only from the SSH-signed tag of an admin on a
qualified commit, with build provenance and SBOM attestations, Trusted
Publishing and an immutable GitHub release
([release process](../release-process.md),
[release verification](release-verification.md)).

**Residual risk.** A compromised signing key or GitHub account of the
maintainer; the [publication runbook](../operations/release-publication.md#signing-key-compromised)
describes the response.

## Abuse cases

- A client edits the node key inside an exported page position to page
  through another graph instance
  ([crafted positions](#crafted-page-positions-and-version-proofs)).
- A client sends a search key such as `1; DROP TABLE` as a filter value
  ([SQL injection](#sql-injection-through-request-inputs)).
- A user creates edges that form a dense cycle and starts a path search
  without limits ([exhaustion](#exhaustion-through-large-or-hostile-graphs)).
- A budget stops a reachability check, and the application grants access
  because it read the result as "not reachable"
  ([incomplete answers](#incomplete-answers-taken-as-complete)).
- A failed group mutation leaves the transaction in an unknown state, and the
  application commits it anyway
  ([transaction](#changes-outside-the-transaction-of-the-application)).

## Assurance cases

### Values reach the database only as parameters

**Claim.** Graph sends application values to the database as command
parameters and names tables and columns only through the identifier quoting
of the EF Core provider.

**Argument.** Filters are translated by EF Core, which parameterizes captured
values; Graph's own commands create every parameter through the type mapping
of its property and build names from model metadata with the provider's
`ISqlGenerationHelper`.

**Evidence.** [MySqlGraphCommand.cs](../../src/Doka.EntityFrameworkCore.Graph.MySql/Storage/MySqlGraphCommand.cs)
creates the parameters; `Observe_ReusedQueryDescriptions_BindFreshCaptureValuesBetweenCompletedLogicalCalls`
in [GraphTraversalAdmissionTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.cs)
observes a captured value as an `Int64` command parameter on every native
engine.

**Assumptions.** EF Core and the provider parameterize the values they
translate, and the model contains no raw SQL fragments from untrusted input.

### Imported positions and proofs are checked before IO

**Claim.** An imported page position or version proof is checked against its
format, version and binding before any native IO, and a failed check ends the
call with `InvalidPosition` or `InvalidVersionProof`.

**Argument.** Import parses a bounded envelope into typed components and
compares them with the binding of the importing query or store; only a
position that passes is handed to the native read.

**Evidence.** [GraphPagePosition.cs](../../src/Doka.EntityFrameworkCore.Graph/Queries/Paging/GraphPagePosition.cs)
and [GraphVersionTransport.cs](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphVersionTransport.cs);
`Import_Import_RejectsOversizedInputBeforeParsing` and
`Import_Import_RejectsIncompatibleEnvelopesAndOrderComponents` in
[GraphPagePositionTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Queries/GraphPagePositionTests.cs);
`Select_Import_RejectsMissingExtraAndWrongTypedComponentsBeforeNativeIo` in
[GraphPagingIntegrationTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphPagingIntegrationTests.cs)
rejects edited and foreign positions without a native command;
`Import_Import_RejectsCrossRoleAndCrossStoreReplay` in
[GraphVersionTransportTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Proofs/GraphVersionTransportTests.cs).

**Assumptions.** None.

### Budget stops are never complete answers

**Claim.** An exact query never reports an incomplete answer as complete; a
budget stop ends an exact call with `BudgetExceeded` and an exploratory call
with a partial result.

**Argument.** The execution scope charges work and retained states before they
happen and reports exhaustion to the terminal, which maps it to a failure for
exact calls and to a partial result for exploratory calls.

**Evidence.** [GraphExecutionScope.cs](../../src/Doka.Graph/Execution/GraphExecutionScope.cs);
`ToListAsync_ZeroTransitionBudget_DistinguishesExactFailureFromExploratoryStop`
and `ToPageAsync_ZeroRetainedBudget_NeverAdvertisesAnUnprovedCompletePage` in
[PublicQueryFailureTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicQueryFailureTests.cs).

**Assumptions.** None.

### The application owns its transaction

**Claim.** Graph never commits, starts or replaces the transaction of the
application.

**Argument.** Writes check for the active, compatible transaction of the
context and fail without one; the product code contains no call that begins,
commits or replaces a transaction, and failed units roll back only to their
own savepoint.

**Evidence.** `AddEdgeAsync_PublicMutation_RequiresTheActualCompatibleHostTransaction`
in [GraphMutationRollbackTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Mutations/GraphMutationRollbackTests.cs)
rejects a write without a transaction and finds none started;
`ExecuteAsync_AtomicGroupFailure_RestoresEdgesAndRemainsInsideHostTransaction`
in [PublicMutationContractTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/PublicMutationContractTests.cs).

**Assumptions.** The application does not commit a transaction whose failure
information is `HostRollbackRequired` or `Unknown`.

### Diagnostics disclose no graph values

**Claim.** Activities and metrics carry no key, value or mapped name of the
application.

**Argument.** Every tag and dimension is chosen from a fixed vocabulary in
code; none is built from model metadata or data.

**Evidence.** [GraphOperationDiagnostics.cs](../../src/Doka.EntityFrameworkCore.Graph/Diagnostics/GraphOperationDiagnostics.cs);
`ContainsNodeAsync_Listener_DoesNotChangePublicMembershipSqlOrDiscloseGraphValues`
in [GraphTelemetryPublicTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Diagnostics/GraphTelemetryPublicTests.cs)
checks the tags of a call with private values and unchanged SQL.

**Assumptions.** None.

## Secure deployment requirements

- Set `QueryDefaults` and `QueryLimits` of `GraphOptionsBuilder` for every
  context that serves client requests: the defaults apply when a call sets no
  `GraphQueryOptions`, and a call cannot raise the limits. No limit has a
  default.
- Read the outcome of an exact call as proved only when it returned without
  `BudgetExceeded`; treat an exploratory result as partial.
- Commit the transaction only when the failure information of a failed write
  allows it; on `HostRollbackRequired` or `Unknown`, roll back.
- Treat exported page positions and version proofs like any client input:
  they are checked, not secret, and grant only what their query grants.
- Keep EF Core sensitive data logging off where logs leave the application,
  because SQL parameters then carry graph keys and values.
- Grant the database account of the application only the permissions the
  [provider setup](../guides/provider-setup.md) lists for its engine.
- Reserve the tables and triggers of an installed change journal for Graph,
  and keep foreign key and uniqueness checks on for every writer, because
  effects are computed from the recorded changes
  ([deployment and permissions](../performance/scalability.md#deployment-and-permissions)).

| Limit | Default | Recommended for requests from clients |
| --- | --- | --- |
| `MaxElapsedTime` | none | the response time the application allows for one request |
| `MaxExaminedTransitions` | none | the largest graph neighborhood a request may examine |
| `MaxRetainedSearchStates` | none | the records a request may hold at once |

## Review triggers

- A new provider adapter or engine is added.
- A new exported token, such as a position or proof format, is added.
- A budget dimension is added or a default limit is introduced.
- Graph takes a new dependency.
- A new kind of working table or schema object is written.
- Graph wraps another EF Core service or changes when it calls the save
  command interceptors.
