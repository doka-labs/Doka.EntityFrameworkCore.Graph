---
id: D-002
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Shared optional search budgets, logical resource accounting, and lifecycle boundaries"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-002 -- Account for search resources in one shared operation scope

## Context and Problem Statement

The agreed search contract has three independently optional limits: elapsed
execution time, examined transitions, and simultaneously retained search states
including required auxiliary data. Host defaults and binding host ceilings
also apply when execution routes change internally. Exact queries remain the
default; exploratory partial results are explicitly requested.

Frontier length alone does not describe retained state. Visited records,
dominance data, stable predecessors, stale priority entries, prefetched edges,
and native working relations can remain alive alongside it. Likewise, returned
SQL rows are not a general measure of transitions examined beforehand. Without
a shared counting standard, subprocedures could interpret the same limit
differently or unintentionally reset it.

This ADR proposes the concrete attribution and lifetime of these consumption
values. Existing domain decisions are treated as binding inputs. The technical
elaboration does not by itself constitute an implementation, provider
qualification, or measurement.

## Decision Drivers

- The same meaning of a limit for direct, native, and multistage routes.
- Account for search work and retained data separately, without a complete additional copy.
- Preserve predecessor evidence and result correctness across frontier changes.
- Keep normal graph operation lightweight without universally enabled limits.
- Report provider capabilities honestly; invent no promise about process RAM or database-internal work.
- Clearly separate responsibilities for limit resolution, consumption, and database enforcement.

## Considered Options

- Shared logical accounting with qualified execution routes
- Independent counters in each algorithm and database command
- Provider-native limits and frontier length only

## Decision Outcome

Chosen option: "Shared logical accounting with qualified execution routes",
because a shared operation scope can preserve the limits already agreed across
all subphases while concrete data storage remains the responsibility of the
respective algorithm or provider.

### Consequences

- Good, because subprocedures share the same remaining limit; auxiliary data and reconstruction do not disappear from the accounting.
- Good, because compact storage, native work, and alternative algorithms remain possible without reinterpreting the unit.
- Bad, because every qualified execution variant must provide traceable evidence of its live data and transition boundaries.
- Bad, because a native SQL form can be unsuitable for a requested limit even though it supports the same unlimited domain query.

### Confirmation

The following evidence constitutes the acceptance criteria. Each deterministic
test separates Arrange, Act, and Assert once; counterexamples have their own
tests.

- Verify an instrumented small search using the counting steps below. Expect the same numbers for reservation, acquisition, transfer, and release; a hidden subphase reset must be detectable.
- Verify a zero limit, an exactly reached limit, and the next required consumption separately. Expect no overrun, silent default, or reinterpretation as a negative domain result.
- Verify stale frontier data, predecessors required multiple times, prefetching, native working rows, and overlapping reconstruction separately. Expect the data accounting defined below through actual release.
- Use a controlled time source for start, database waits, consumer pauses, and completion. Expect shared elapsed time without a machine-dependent runtime threshold.
- Verify exact and explicitly exploratory calls, and a page with a requested total count. Expect distinguishable termination reasons; an incomplete total count must not appear exact.
- Verify the SQL and resource sequence for each native provider/mapping/options combination. Expect either proven enforcement of the requested standard or an identifiable missing prerequisite before domain effects.
- Verify cancellation and errors at every resource handoff. Expect reader/working-set cleanup and preserved host responsibility for the transaction and connection.

## Pros and Cons of the Options

### Shared logical accounting with qualified execution routes

- Good, because the standard is centrally defined and consumed by different data representations.
- Good, because an optional limit forces no particular priority queue, CLR object shape, or complete materialization.
- Bad, because data transitions and native execution require more evidence than a single loop counter.

### Independent counters in each algorithm and database command

- Good, because an algorithm can adapt its local counting logic directly to its loops.
- Bad, because reconstruction, prefetching, or the second SQL command could receive the full limit again, and semantically identical subtasks would be measured differently.

### Provider-native limits and frontier length only

- Good, because existing recursion depths, command timeouts, and queue sizes could be used without further shared accounting.
- Bad, because these quantities represent neither the agreed transition unit nor all live auxiliary data or the time budget of the entire call.

## More Information

#### 1. Responsibilities and one shared scope

Host integration resolves the requested value for each dimension, or otherwise
the host default, and caps it at any host ceiling. A host ceiling remains
effective even without a call value or default. If all three values for a
dimension are absent, no numeric default arises for that dimension. Different
dimensions are not converted into each other. This internal attribution does
not extend public limit types, error forms, or options.

An internal operation-bound resource scope owns the resolved limits, execution
start, and required consumption values. The algorithm reports transition
examinations and the lifetime of its data. The provider is responsible for
corresponding native enforcement and its reported prerequisites. Result
processing is responsible for proving which statement is completely established
at termination.

Start validation after execution begins, forward/backward preprocessing,
search rounds, candidate validation, required follow-up reads, reconstruction,
sorting, and a requested page with an exact total count share this scope to
the extent that they produce the same logical answer. An internal strategy
change, a new database command, or a qualified internal retry resets no values.
Reexamined transitions incur search work again.

A new independent public call or a new independent enumeration receives a new
scope under the host rules then in effect. This creates no resume contract
or hidden repetition of a failed mutation. Host cancellation rules spanning
calls continue to apply. These search budgets are no new general transaction,
mutation-volume, or maintenance limit. In particular, preparing a mutation's
input does not turn its batch target into a search budget.

#### 2. Elapsed execution time

Time starts at actual execution. For deferred asynchronous enumeration, this
is the first actual execution resulting from an element request, rather than
creation of the enumerable. From that start, Graph processing, checks required
within execution, database/lock waits, repeated work, and consumer pauses in
the same open execution continue to count. Later use of a fully handed-off
materialized result is no longer included.

Execution uses a time source suitable for elapsed time; normalization of
domain edge interval times is not responsible for this. Remaining time is
checked before another algorithmic work step, materializing a segment, and
another database command. Cancellation or a qualified native timeout can
assist, but does not replace the shared time reference. A command timeout
per SQL command is not such an overall limit.

Reaching the time limit permits no further domain search work. It guarantees
neither immediate interruption of a noninterruptible command, automatic
disposal of an inactive consumer, nor a fixed return time including error
cleanup. Required cleanup continues after exhaustion and is identified as such.

#### 3. Cumulative search work

One unit is the actual examination of a concrete edge in a concrete traversal
direction from a concrete search state. Examination includes deciding whether
this transition is usable under the effective graph, condition, cost, or
time rules.

- The same edge from two labels of the same node yields two units.
- Reexamination after an improvement or search round counts again.
- An examined and then discarded transition counts even without a new state.
- Two directions of an undirected relationship are two examined transitions if both are actually checked from suitable states.
- Merely reading or prefetching an edge projection is not yet examination. If prefetching already performs the concrete transition check, it counts there.
- Removing a stale frontier snapshot, hash comparison, sorting, or copying counts as no additional transition. They still consume time and, where applicable, retained data.

One unit is acquired before each next examination begins. If it is no longer
available, examination does not occur. Examinations already performed or begun
are not refunded by discarding their result, backtracking, or rolling back a
database working relation. Unused reservations for a native group may be
released if the provider can prove nonconsumption. Otherwise it must not
claim an exact remaining limit.

This unit is neither a CPU instruction count nor the number of physically
read database rows, SQL output rows, or examined index tuples. It does not
turn the database optimizer into a generally bounded computation engine.

#### 4. Standard for simultaneously retained records

Every simultaneously required logical graph search or auxiliary record is
counted. The unit is neither a CLR object nor an array, SQL command, or entire
relation. Packed arrays and tables with many entries contain correspondingly
many records. One record may carry multiple fixed scalar fields for its one
role; a container for arbitrarily many independent entries does not thereby
become one unit.

| Data | Counting unit and boundary |
| --- | --- |
| Search label/state | One independently retained state with node, search side, cost/time/budget label, and any inline predecessor fields. Different labels of the same node remain distinct. |
| Visited record or dominance data | Every separately retained key, state, or summary record. A view of already counted state fields does not count again. |
| Frontier | Every separately retained snapshot, ticket, or position entry, even if it carries only a state identifier and priority. Stale snapshots not yet removed remain included. |
| Stable path evidence | Every separately retained predecessor/witness record. Inline fields of an already counted state are not counted twice; independent old witnesses that remain alive are. |
| Edge reading | Every retained narrow edge projection and separately retained neighborhood/prefetch management entry. A partially read neighborhood remains marked as partially known. |
| Native work | Every logical row of a search/auxiliary relation explicitly created by Graph, with the same role attribution as in memory. Native indexes on these rows create no further logical rows. |
| Transition candidates | Every fully constructed candidate simultaneously required alongside existing data, regardless of whether it is an object, struct, stack value, or native row. |
| Reconstruction/output preparation | Every additionally retained path step, separately buffered result reference, and required management record until proven handoff or release. |

A heap slot containing a frontier snapshot is precisely that one frontier
record, rather than an additional record because of its storage location.
A separately maintained key-to-position entry, however, is its own auxiliary
record. An alias, a variable referencing the same record, or a native index
view creates no additional domain entry. An independently stored copy, even
with identical values, counts additionally during its lifetime. The standard
thus remains independent of object allocation while keeping distinct actually
required auxiliary data visible.

A short-lived scalar validation result without a constructed candidate record
requires no artificial record allocation. Once it becomes a candidate retained
alongside other data, the reservation rule applies. A strongly dominated state
may be released only when no required path evidence, valid candidate, or other
subphase still needs it. Shared predecessors count once per actually retained
record, rather than once per path referencing it.

Unused array/pool capacity is not a live record. Its byte size still belongs
to footprint diagnostics. The same applies to key width, variable payloads,
BigInteger limbs, parallel copies during capacity changes, driver buffers,
and database-internal spools outside Graph's control. The record limit
promises no byte or process RAM ceiling. Native implicit execution state may
remain outside this controlled accounting only if capability reporting does
not claim a stronger actually enforceable standard than the evidence supports.

#### 5. Reserving, transferring, and releasing

Before constructing or enlarging data, the resource scope checks the required
increase. A successful reservation already claims that increase against
concurrent subphases; it is not charged again after acquisition. The sum of
live data and outstanding reservations must not exceed the effective limit.
Failed acquisition returns an unused reservation.

Transferring the same record between frontier, visited evidence, or path
reconstruction is not release and recreation. If two independent representations
exist simultaneously during transfer, both must be covered during the overlap.
An in-place update must not overwrite an old priority or predecessor version
still required. An optimized frontier with at most one entry per open state
remains a comparison candidate; lazy multiple entries remain the reference.
The counter does not predetermine a production winner.

Release occurs only when no executing consumer, reader, validity evidence, or
result construction still requires the record. Capacity returned for reuse
may remain as unused capacity, but must not indefinitely retain payloads that
remain reachable. Result handoff ends Graph accounting for that record only
when the result is independently valid and Graph need retain no further owned
copies or evidence for it. Host-side collection of stream values already
handed off creates no new Graph memory promise.

Reservation, result counts, and counter arithmetic must not overflow.
Comparisons against remaining finite limits use no wraparound. Absent budgets
justify neither measurement objects allocated per transition nor unused
counting structures. Optional telemetry may use inexpensive separate recording
without deriving a limit or an exact number that was not measured.

#### 6. Native enforcement and capability reporting

Native recursion remains preferred if it fulfills the entire requested
combination. A qualified explicit database working-set route remains planned
alongside it. A native recursion limit does not replace the transition unit.
A subsequent COUNT over output proves neither search work already consumed
nor peak retained data.

A variant with a requested limit must bound each necessary increase before
execution or have equivalent native evidence. With a server-side unknown
candidate count, discovering overflow only after arbitrarily large creation
is insufficient. Controlled subsets, reservations, and native auxiliary
relations are possible tools; complete graph materialization solely for the
counters is neither required nor an accepted shortcut.

If enforcement is unavailable, Graph selects a route qualified for the
combination or explicitly reports the missing prerequisite. No requested limit
is silently ignored. The same adapter for MySQL and MariaDB may use different
qualified SQL routes for this. SQL Server does not restrict the other
providers to its mechanisms.

Native temporary tables and explicitly configured installed work tables retain
their respective host, session, transaction, and cleanup conditions. A canceled
command provides no guarantee that the resources it created have disappeared.
The host connection is not secretly replaced, and a contaminated session is
not treated as cleanly reusable.

#### 7. Boundary cases and manually derived examples

All following numbers describe only small evidence cases, rather than defaults,
production thresholds, or measured performance.

| Case | Derivation and expected boundary |
| --- | --- |
| Chain A -> B -> C | If precisely these two transitions are each examined once, search work is 2. Limit 2 permits both; another required examination must not begin. |
| Reexamination | If A -> B is later examined again from another label and discarded, previous work 2 rises to 3. No new state is required for this. |
| Lazy Frontier | One state record and two separately retained snapshots, one stale, yield 3 retained records. Removing the old snapshot reduces this to 2 and creates no transition unit. A separate position entry would count additionally. |
| Prefetching | Two loaded edge projections occupy 2 records in addition to required management data. Without a concrete transition check their work consumption is 0. Later examining one projection twice yields 2 work units. |
| Shared witness | Two candidates reference the same separately retained predecessor. This predecessor counts once and remains after one candidate is removed as long as the other requires it. |
| Reconstruction | Three still-required inline-linked state records and two already constructed separate output steps yield 5. Before construction, the third output step requires coverage for 6 or correct release or reuse. |
| Copy transfer | An old and a new separately stored candidate overlap briefly. Even without another transition their combined data count is 2; prematurely subtracting the old one is prohibited. |
| Zero limit | No transition examination or retained record in this dimension is permitted. A provable zero-length path may be possible without search data; if concrete execution requires a start record, even that record must be checked against the limit. |
| Shared page and count | If page determination consumes 2 examinations and the exact total count another 3, consumption is 5. A budget of 4 does not permit outputting the total count as exact. |
| Time with a pause | Execution of 2 time units, a consumer pause of 5, and a database wait of 3 yield 10 elapsed units. The pause increases no transition count but leaves retained records alive. |

An exactly reached cardinal limit is permitted. The next required acquisition
beyond it is prohibited. An algorithm must still be allowed to perform its
normal termination check insofar as this requires no new prohibited work or
data increase; reaching the counter value alone proves neither success nor
incompleteness.

#### 8. Results and error cleanup

An exact answer may be reported as found, optimal, or having no permissible
path only to the extent that its required proof is complete. Budget exhaustion
is a distinguishable termination reason, rather than proof of unreachability
or absence of a finite cost minimum. Exploratory output may only be explicitly
requested; it identifies completeness and supplies only domain-valid,
sufficiently proven candidates. A target found before the optimality proof
completes is not silently promoted to the exact optimum.

If reconstruction or exact counting exhausts the limit, no truncated path or
unverified number is handed off as a complete result. An exploratory candidate
already handed off makes later errors or incompleteness visible and does not
reset the scope.

After cancellation, readers, pooled payloads, and native working relations
remain owned by the responsible segment until actual release. Cleanup must
not use a canceled call token as grounds to omit required releases. Failed
cleanup is reported recognizably; a zero counter must not pretend resources
have already been removed. Host rollback, host retry, and the connection
lifecycle remain with the host; this creates no Graph commit, SaveChanges,
or new persistent snapshot or resume component.

### Re-evaluation Triggers

- A new search variant introduces retained data that cannot be attributed here or a different transition unit.
- A provider/driver/EF change affects native interruption, internal buffering, or the provable data limit.
- A comparison between reference and optimization shows different counts unexplained by documented differences in live data.
- Real footprint diagnostics show relevant capacity, key-width, or numeric-width effects despite a small record count. First examine the cause and representation; this implies no automatic public byte budget.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: Shared counting standard documented as a technical elaboration of existing search-budget, host-limit, and time-reference contracts; no historical acceptance or implementation claimed.

- 2026-10-29: Record incorporated into the standalone repository corpus; sources and contract/case identifiers preserved. Incorporation grants no new acceptance or implementation confirmation.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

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

- [Shared execution scope](../../src/Doka.Graph/Execution/GraphExecutionScope.cs), [budget counter](../../src/Doka.Graph/Execution/GraphBudgetCounter.cs) and [query options](../../src/Doka.Graph/Execution/GraphQueryOptions.cs) own independently optional dimensions and actual execution accounting.
- [Scope tests](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.cs) and [ownership observations](../../tests/Doka.Graph.Tests/Execution/GraphExecutionObservationsTests.cs) exercise accounting boundaries. Their results are the TRX results of the CI and release runs.
- [Bounded input/command preparation](D-003-bounded-input-and-command-batches.md) has its own payload/transport responsibilities; internal batch sizing is not another public query budget.

### Sources

- [.NET Stopwatch](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.stopwatch?view=net-10.0) (primary source; retrieved 2026-10-28). Documents elapsed-time measurement; does not prove existing Graph enforcement.
- [EF Core efficient querying](https://learn.microsoft.com/en-us/ef/core/performance/efficient-querying) (primary source; retrieved 2026-10-28). Distinguishes streaming from buffering and describes additional internal buffering, including retry strategies and split queries. Asynchronous output alone therefore does not establish a global memory limit.
- [MySqlConnector connection reuse](https://mysqlconnector.net/troubleshooting/connection-reuse/) (primary source; retrieved 2026-10-28). Further commands on the same connection must not bypass a still-open reader.
