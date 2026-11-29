---
id: D-025
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Exact BCL clock-map inversion and complete typed calendar recurrence"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-025 -- Resolve calendar rules through the exact UTC clock map

## Context and Problem Statement

Calendar recurrence needs explicit gap/fold strategies, two window forms,
selected boundary pairing, invalid-window handling, missing-day policies
and rule-global Count. The accepted records D-006 through D-013 own those
choices. A calendar position remains availability of the original edge.

A local clock value does not always have a UTC inverse. Conversely, folds
can have two inverses. Framework convenience APIs choose defaults, clamp
ranges or classify daylight changes without fully describing all base-offset
changes. Public adjustment descriptors can also lose exact raw boundaries.
Neither a local classifier nor a sampled search proves the requested gap.

The implementation needs one qualified framework adapter and one exact
partition, while ordinary structural operations and UTC periods remain
independent of calendar preparation.

## Decision Drivers

- Preserve every accepted explicit calendar policy and Count/bound rule.
- Determine local existence from the actual UTC clock map.
- Prove all relevant offset boundaries without hourly probing.
- Keep framework coupling in one adapter with primary-source provenance.
- Preserve native faults only when the operation needs their path.
- Own immutable snapshots separately from per-operation cells and queues.
- Reuse the existing recurrence contribution and exception pipeline.
- Avoid new dependencies, implicit defaults and global unbounded caches.

## Considered Options

- Closed raw snapshot and complete UTC partition with inverse images
- Public adjustment descriptors plus local classifiers and probing
- Third-party zone-interval authority

## Decision Outcome

Chosen option: "Closed raw snapshot and complete UTC partition with inverse images", because
it retains the actual framework source data and native UTC-offset authority
while keeping gap/fold semantics explicit and independently testable.

A closed write-only DataContractSerializer capture reads the framework's
ISerializable output. It never deserializes objects or accepts external CLR
type names. The snapshot retains exact raw adjustment data and transitions.
A lazy UTC cut generator supplies complete constant-offset cells; actual
BCL offset calls label them. Their inverse local images determine existence,
gaps and folds.

### Consequences

- Good, because base-offset changes and daylight changes use the same
  actual clock-map definition.
- Good, because source coupling, schema handling and transition arithmetic
  have explicit owners instead of drifting into calendar consumers.
- Good, because no additional time library or alternate zone database is
  introduced.
- Bad, because raw serialization schema and runtime decision branches are
  compatibility dependencies that need re-evaluation when they change.
- Bad, because this capture route requires dynamic code and preserved
  metadata; it does not establish trimming or AOT qualification.
- Bad, because preparation and working partitions consume resources that
  must be owned, reused and included in footprint diagnostics.

### Confirmation

Author-time probes were independently rebuilt and executed on runtime
10.0.14. They establish the metadata and classifier limitations below;
they are not a completed Graph calendar resolver.

Product confirmation requires independent literal dates, explicit UTC
interval maps and exhaustive tiny tick domains, together with source-to-cut
review. All 107 accepted case IDs retain their identities. Core evidence
cannot complete atomic mutation, journey or native provider obligations.

Required boundaries include raw one-tick changes, previous/current offsets,
both signs of daylight delta, fixed/floating transitions, year markers,
leap normalization, zero/MaxValue inverses, deferred faults and real named
zones. Count, window pairing, ordered output and ownership need separate
tests. No CPU, elapsed-time or allocation threshold is a test gate.

The independent Release core run on 2026-10-29 passed 56,583 cases, including
330 calendar executions, with zero failures or skips. It used SDK 10.0.403
and runtime 10.0.14. The calendar cases cover 98 core base IDs and include
literal UTC intervals, real named-zone gaps/folds, raw tick islands,
multi-rule/year-marker cases and ownership/cancellation failures. Targeted
red regressions preceded the fixes for mutable native rule arrays, distinct
cancellation tokens, alias identity and past-position bounds. This evidence
does not complete the later native, atomic or journey obligations.

## Pros and Cons of the Options

### Closed raw snapshot and complete UTC partition with inverse images

- Good, because it preserves the supplied framework zone's exact raw data
  and uses its native UTC offsets as labels.
- Good, because one adapter isolates schema/runtime coupling.
- Bad, because complete cut generation and narrow dynamic-code activation
  are additional implementation and qualification responsibilities.

### Public adjustment descriptors plus local classifiers and probing

- Good, because these APIs are convenient for ordinary daylight examples.
- Bad, because public descriptors can erase exact UTC rule activation.
- Bad, because local classifiers miss real base-offset gaps; finite probes
  can skip short valid intervals and cannot prove nearest boundaries.

### Third-party zone-interval authority

- Good, because a library with a public complete interval model can offer
  a cleaner transition boundary.
- Bad, because it introduces an external dependency requiring approval and
  an explicit choice of zone-data authority.
- Bad, because another database or BCL adapter is not automatically equal
  to the supplied framework clock map.

## More Information

### Exact source and observed API limits

The installed runtime identifies VMR commit
0427b9abbead3fa64c6655eb4290c537397131fa. Its official manifest maps the
runtime repository to 6aa72daa24f66c01c3d7b6a32519e9d21396deec. TimeZoneInfo,
its Unix adaptation, AdjustmentRule and TransitionTime were independently
retrieved at both revisions and byte-compared. All four also match the
verified v10.0.0 copies. This establishes source equivalence for the audited
files, rather than assuming patch behavior from a similar version.

The author-time 10.0.14 probe reproduced:

| Observation | Consequence |
| --- | --- |
| Equal public adjustment arrays can conceal different exact raw UTC activation ticks. | Public descriptors alone are not a complete event source. |
| Raw capture preserves DateStart/End ticks and Kind, base/daylight deltas and NoDaylightTransitions. | The needed data is available without object deserialization. |
| Custom base deltas can contain one tick. | Do not assume minute precision. |
| Apia 2011-12-30 noon and its last tick have no UTC inverse while IsInvalidTime is false. | The local daylight classifier cannot own existence. |
| Kathmandu 1986-01-01 00:00 through 00:15 has the same mismatch. | Non-DST base changes require clock-map inversion. |
| Lord Howe's 30-minute daylight gap agrees with the inverse. | Ordinary daylight examples alone would miss the problem. |

Apia's UTC offset changes from -10 to +14 hours; Kathmandu changes from
+05:30 to +05:45. The exact UTC inverse and native roundtrip were checked at
the transition, neighboring ticks and interior local points. A disagreement
with a local classifier must not reject these legitimate named zones.

### Snapshot ownership and activation

The capture accepts only TimeZoneInfo and its closed known framework types:
AdjustmentRule array, AdjustmentRule, TransitionTime and DayOfWeek.
Validate namespaces, nesting, required/duplicate fields, enum values, date
kinds, ticks, transitions and raw order. Unknown schema fails visibly.
Field-name recognition alone is not a runtime-semantic proof.

A streaming capture sink retains compact descriptors, not an XML DOM.
Scratch data is released. Snapshots are supplied or reused by explicit
model or operation owners; no host context, connection or tenant is captured.
Do not serialize the same prepared zone for every occurrence or edge.

The native zone retained by a snapshot must own its raw rule array too.
Disabled-DST custom zones can retain a caller-supplied mutable array. The
closed serialization surrogate replaces that array with a shallow private
copy before serializing its immutable rule objects. Its callback inspects
the actual object; the declared target type can be System.Object. Capture
and the private native zone use the same copied raw rules, including
NoDaylightTransitions, and preserve the original Supports flag. Null raw
rules require no array callback. No object deserialization is involved.

Publish only complete snapshots. Canceled preparation cannot poison
shared metadata. Operation-owned cells, pending ranges and copies acquire
capacity before construction and release it at actual cleanup. Existing
immutable model data has its separate lifetime.

Preserve RequiresDynamicCode and RequiresUnreferencedCode at the narrow
calendar activation boundary. A dynamic-code-supported flag alone cannot
prove that trimming preserved metadata. Do not suppress these diagnostics
or place calendar restrictions on structural/UTC-only APIs. An unknown
runtime major alone does not introduce a new runtime barrier; actual schema,
route qualification and changed semantics remain distinguishable.

### Exact cut primitive and rule selection

Let B be base offset, d(r) base delta, D(r) daylight delta and
O(r)=B+d(r)+D(r). Previous means the preceding raw rule, or the same rule at
index zero. Preserve order and date kinds. Use extended integer arithmetic;
M+1 after DateTime.MaxValue.Ticks is finite, not positive infinity.

For f(t)=t+C, comparisons >=K or<K change at K-C; <=K or>K change at K-C+1.
Keep one-tick cells.

| Needed branch | Cut or construction |
| --- | --- |
| UTC lookup, UTC-kind raw start/end | S and E+1 |
| UTC lookup, Unspecified start/end | ceilDay(S)-B and floorDay(E)+oneDay-B |
| UTC extreme branches | January 2, year 1; final December31 midnight+1tick |
| Year selectors | January1 cuts for both t.Year and (t+B).Year |
| Constant local lookup, UTC-kind start S>0 | S+O(previous) |
| Constant local lookup, UTC-kind end E<M | E+O(current)+1 |
| Constant local lookup, UTC extremes | Source-clamped predicate is constant true. |
| Constant local lookup, Unspecified dates | ceilDay(S) and floorDay(E)+oneDay |

The local selector is needed only for the UTC marker helpers' fixed-date
lookups. Do not build a separate production local-classifier engine.

Match the source binary-search comparisons rather than choosing the first
apparently containing interval. Every comparator is constant inside an
initial slab, so the search path and selected raw rule remain constant.

### Daylight constants, years and UTC markers

For a selected rule and year, a NoDaylightTransitions start is
clamp(DateStart+O(previous)); its end is clamp(DateEnd+O(current)).
Otherwise construct the exact fixed/floating transition dates.

A fixed transition clamps its requested day to the target month's length.
Floating weeks 1 through 4 use the first matching weekday plus 7*(week-1).
Week 5 uses the last matching weekday. Add the exact stored clock ticks.

Raw year-marker tests require month/day January 1 and clock time below one
second, with NoDaylightTransitions excluded. Do not add a fixed-date
requirement. UTC start offset is O(previous) for NoDaylightTransitions,
otherwise B+d(current); end offset is O(current).

Preserve the previous/next-year helpers and range guards. The previous-year
success substitutes its daylight start-B-previous base delta. Next-year
success uses its daylight end-O(next), or December31(nextYear)-O(next) for
the explicit marker branch. Use the literal fallback boundaries when no
helper applies. December31 there means midnight, not the final year tick.
A successful helper's ignoreYearAdjustment flag is not reset by another
unsuccessful helper.

For fixed input/target years, AddYears is piecewise translation. Emit the
leap-clamp breakpoint at February 29 for leap-to-common normalization or
March 1 for common-to-leap. Then emit comparison preimages in source order:

```text
start > end:
    time < end OR time >= start
otherwise NoDaylightTransitions:
    time >= start AND time <= end
otherwise:
    time >= start AND time < end
```

Thus NoDaylightTransitions is not a blanket inclusive-end rule before the
southern branch. The exact source guards determine which adjacent-year
constants and normalizations are needed.

Do not eagerly execute an inactive overflowing DateTime expression while
generating cuts. Wide symbolic candidates cannot make an otherwise valid
request fail. A fault is retained for the actually needed native cell/path;
a larger cached slab may contain a deferred fault without rejecting queries
of other cells.

### Actual UTC cells and local inverses

The complete possible-offset superset is:

```text
{B} union {B+d(r), B+d(r)+D(r) for every raw rule}
```

Do not impose a universal minute or +/-14-hour restriction on every member.
For local coverage L0,L1), possible UTC points lie in
[L0-maxOffset,L1-minOffset) intersect[0,M+1).

Label each exact UTC cell with the actual native offset o. Its unclamped
local image is [u0+o,u1+o). Active images provide inverse candidates
u=local-o. Sort and deduplicate exact eligible UTC candidates. Conversion
clamp plateaus are not real additional inverses.

Connected empty components between proved images supply actual gap ends
and widths. Generate neighboring slabs lazily until the needed component
is proved, without a fixed probe distance, assumed maximum gap or arbitrary
iteration cutoff. A component caused by the UTC representation boundary
remains a classified range/resolution problem.

Native arithmetic faults at unrelated coefficient probes do not invalidate
a successful real inverse. If no real inverse exists, retain the original
fault: for attempted u=x-o in fault cell [a,b), its coefficient image
[a+o,b+o) contains x. It therefore intersects every proposed gap containing
x and cannot be proved irrelevant by the same exact-image gap test.
Fault diagnostics and successful candidates have explicit, separate
retained ownership; an irrelevant diagnostic is released before its
replacement candidate is acquired.

### Calendar policy and ordered-source execution

Keep every explicit gap and fold choice from D-006/D-009. Shift means one
literal shift by the actual gap width. Resolve that target; if it remains
unresolvable or outside range, report the specific resolution problem.
Do not recurse or substitute another policy silently.

Boundary and elapsed-duration forms remain separate. Selected partners
are paired only as D-010 specifies. Validate all selected partners; a
successful one cannot conceal another selected error. Omit/error for an
unusable generated window applies only to empty or reversed selected pairs,
not to configuration, zone, precision, range or native failures.

Use the anchor's local date. Same-date candidates may precede its clock.
Daily, single-weekday weekly, monthly and yearly indices remain aligned
to the original pattern; missing-day clamping never shifts the next phase.

Resolve and validate a logical position, then count it once when at least
one positive selected window survives. Count precedes original-start
filtering, hard-end clipping, exceptions and union. Do not refill.

Resolved UTC starts can reorder even when local positions are ordered.
An accounted pending queue may emit only when the next unresolved nominal
local start minus maximum possible offset proves that no future position
can precede it. A Count-exhausted prefix does not inspect later positions
merely for ordering. Actual pending windows are independent retained records.

Feed selected ordered ranges to the existing contribution cursor. Reuse
its exception ownership, canonical union, batches and honest watermark.
Calendar iterations are not invented graph-transition units. Without a
prefix-rank proof, Count-bearing history is scanned; direct seeking needs
a maximum-end/lookback proof. There is no hidden search year or horizon.

Without Count, a coarse period seek is followed by a position-specific
past-boundary proof before applying missing-day or clock policies. Both
steps consume the same conservative envelope relative to the candidate
local date:

```text
max(nominal end, nominal start + 1 tick) + (maxOffset - minOffset) - minOffset
```

The start term preserves required validation of empty or reversed windows.
The coefficient span covers one literal forward gap shift and a later fold
partner. Month/year displacement belongs only to the coarse period bound;
the tighter position proof uses the actual clamped possible date. Count
history is never skipped by this proof. Long elapsed windows and local
end-day offsets retain every possible carry-in contribution.

Per-demand cancellation reaches long position scans, inverse/cut work and
native exception reads. The shared execution token remains immutable. A
read links two different cancelable tokens once when necessary; equal or
noncancelable-token paths allocate no linked source. Cleanup releases
ownership after cancellation without inventing complete coverage.

### Current framework adapter ownership

CalendarZonePreparation is the only calendar-facing preparation boundary.
Net10CalendarZoneMetadata captures the exact raw framework contract; its nested
SnapshotWriter and RuleMath parts isolate serialization shape and native rule
selection. The former standalone writer/math types are no longer independent
owners. The snapshot still preserves tick-level activation, base-offset deltas
and NoDaylightTransitions behavior.

The public Unix GetAdjustmentRules export reconstructs local-facing rules and
truncates time-of-day precision. Replacing raw capture with that export would
change the accepted exact clock-map behavior. The closed adapter therefore
remains deliberately version-sensitive, with schema rejection, exact-boundary
and malformed-source tests. It is not a general framework serialization API.

Finite and true-bound recurrence consumers share GraphRecurrenceUnion;
GraphFiniteRecurrenceCuts preserves sorted disjoint bounded exception batches,
while arbitrary true cuts retain their own normalization contract. Neither
adapter duplicates source union/lookahead arithmetic.

### Accepted case and integration boundaries

The 107 accepted IDs comprise 8 GAP, 14 CW, 13 GW, 10 CF, 13 CP, 11 MD, 18 RC
and 20 RB. At the original Core checkpoint, the eight structural-isolation cases
still required actual provider projection and role integration. Current
integration evidence comes from the native and provider tests; a passing Core
run alone does not establish every native case. Constructing an unused calendar
rule beside a structural traversal does not prove these obligations. The
raw-construction test checks only that construction itself does not activate
zone preparation. GW-009 retains its later atomic-mutation obligation. RB-019
retains its journey availability-mode obligation. EF translation and reader
qualification also need their own actual execution.

### Re-evaluation Triggers

- A framework schema or relevant offset-decision branch changes.
- New zone data exposes an unrepresented actual transition.
- A different time-zone authority or AOT route is concretely required.
- Whole-footprint evidence exposes repeated snapshot work or retained copies.
- A needed policy replacement cannot be resolved literally.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recording context: after exact-source,
  runtime-probe and calendar pipeline review.
- 2026-10-29: Corrected the proposed local-classifier authority using
  independently reproduced named-zone counterexamples before implementation.
- 2026-10-29: Recorded the independently verified calendar core and its
  explicit integration limits after source, functional, concurrency,
  performance and test review. Acceptance of this proposed record remains
  separate from executed implementation checks.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: Isolated exact raw framework capture and comparison in Net10CalendarZoneMetadata and shared recurrence source union; preserved finite/true-bound output and exception contracts. Current Core confirmation is separate from this still-unmodified approval status.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the [decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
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

### Implementation References

The implemented core uses [calendar
preparation](../../src/Doka.Graph/Recurrences/CalendarRecurrencePreparation.cs),
[owned zone
capture](../../src/Doka.Graph/Recurrences/CalendarZonePreparation.cs), [closed
.NET 10 metadata
adapter](../../src/Doka.Graph/Recurrences/Net10CalendarZoneMetadata.cs), [nested
snapshot
writer](../../src/Doka.Graph/Recurrences/Net10CalendarZoneMetadata.SnapshotWriter.cs),
[isolated native rule
comparison](../../src/Doka.Graph/Recurrences/Net10CalendarZoneMetadata.RuleMath.cs),
[the exact UTC
partition](../../src/Doka.Graph/Recurrences/CalendarZonePartition.cs), [clock
inversion](../../src/Doka.Graph/Recurrences/CalendarClockMap.cs) and [the shared
ordered
source](../../src/Doka.Graph/Recurrences/CalendarRecurrenceRangeSource.cs).
Independent expectations and counterexamples are in [partition
tests](../../tests/Doka.Graph.Tests/Recurrences/CalendarZonePartitionTests.cs),
[bounds tests](../../tests/Doka.Graph.Tests/Recurrences/CalendarBoundsTests.cs)
and [ownership
tests](../../tests/Doka.Graph.Tests/Recurrences/CalendarOwnershipTests.cs). The
107 accepted rows keep their identifiers in D-006 through D-013. The complete
Core command is `dotnet test tests/Doka.Graph.Tests/Doka.Graph.Tests.csproj
--configuration Release`. Accepted policies remain in D-006 through D-013.
Shared UTC contributions are in [D-023](D-023-utc-recurrence-and-coverage.md).
Native, atomic mutation and journey behavior is tested in the native and
provider tests; this adapter record does not infer it from Core tests.

### Sources

- [Pinned .NET 10.0.14 Unix adjustment-rule export](https://raw.githubusercontent.com/dotnet/runtime/v10.0.14/src/libraries/System.Private.CoreLib/src/System/TimeZoneInfo.Unix.cs) (primary source; retrieved 2026-11-03).

- [Official runtime source manifest](https://raw.githubusercontent.com/dotnet/dotnet/0427b9abbead3fa64c6655eb4290c537397131fa/src/source-manifest.json) (primary source; retrieved 2026-10-29).
- [Exact TimeZoneInfo implementation](https://github.com/dotnet/dotnet/blob/0427b9abbead3fa64c6655eb4290c537397131fa/src/runtime/src/libraries/System.Private.CoreLib/src/System/TimeZoneInfo.cs) (primary source; retrieved 2026-10-29).
- [Exact Unix adaptation](https://github.com/dotnet/dotnet/blob/0427b9abbead3fa64c6655eb4290c537397131fa/src/runtime/src/libraries/System.Private.CoreLib/src/System/TimeZoneInfo.Unix.cs) (primary source; retrieved 2026-10-29).
- [Exact AdjustmentRule data and markers](https://github.com/dotnet/dotnet/blob/0427b9abbead3fa64c6655eb4290c537397131fa/src/runtime/src/libraries/System.Private.CoreLib/src/System/TimeZoneInfo.AdjustmentRule.cs) (primary source; retrieved 2026-10-29).
- [Exact serialization surrogate substitution](https://github.com/dotnet/runtime/blob/6aa72daa24f66c01c3d7b6a32519e9d21396deec/src/libraries/System.Private.DataContractSerialization/src/System/Runtime/Serialization/XmlObjectSerializerWriteContextComplex.cs) (primary source; retrieved 2026-10-29).
- [Exact serialization entry processing](https://github.com/dotnet/runtime/blob/6aa72daa24f66c01c3d7b6a32519e9d21396deec/src/libraries/System.Private.DataContractSerialization/src/System/Runtime/Serialization/XmlObjectSerializerWriteContext.cs) (primary source; retrieved 2026-10-29).
- [Microsoft: types supported by DataContractSerializer](https://learn.microsoft.com/en-us/dotnet/framework/wcf/feature-details/types-supported-by-the-data-contract-serializer) (primary source; retrieved 2026-10-29).
