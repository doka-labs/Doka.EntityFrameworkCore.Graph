---
id: D-013
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Independent inclusive last-window-start and exclusive availability-end bounds combined with occurrence count"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-013 -- Separate recurrence start limits from availability end limits

## Context and Problem Statement

A rule end can mean the last permitted start of a generated window or
the end of its effective availability. For a window from October 30,
2026 at 22:00 UTC to October 31 at 02:00 UTC, these contracts differ:
a start bound on October 31 at 00:00 admits the entire window; a hard
availability bound at that instant shortens it to 22:00 through 00:00.

[Occurrence counting](D-012-recurrence-occurrence-counting.md) is accepted:
a validly generated logical date counts once before exceptions, even
if it yields multiple windows. As the final calendar coordination topic,
this record clarifies time bounds, their equality rules, and interaction
with that count.

This concerns optional UTC-periodic and calendar sources. Already
accepted time types, UTC conversion, precision, half-open availability
intervals, and journey deadlines are not reopened. An Until field not
previously specified in detail does not automatically determine the
domain meaning.

## Decision Drivers

- Distinguish the last window start and the end of effective availability in domain terms.
- Name each bound unambiguously without implicit changes of meaning.
- Combine Count and time bounds without replacement dates or restarting per request.
- Preserve accepted window pairing and logical occurrence identity.
- Separate calendar errors from ordinary restriction of a valid window.
- Reuse shared counting/bounding rules and existing interval operations.
- Create no new calendar requirements or evaluation costs for structural graph operations.

## Considered Options

- A: Support only an inclusive last-window-start bound
- B: Support only an exclusive availability-end bound
- C: Support separately named and independently optional start and availability bounds

## Decision Outcome

Chosen option: "C: Support separately named and independently optional start and availability bounds", because
a last permissible start and a hard end of availability express different
requirements. Separate roles make both expressible individually and
together without introducing a mode that changes the meaning of the
same Until field.

The user accepted C. Both time bounds and the positive occurrence count
are independently optional. All set bounds act together as restrictions
of the same rule contribution.

The domain roles are called LastWindowStartUtc and AvailabilityEndUtc
here. They explain the meaning without already specifying new final
C# signatures or mandatory host columns:

- LastWindowStartUtc: The original start of a resolved, paired, valid
  UTC window must be less than or equal to the bound. An admitted window
  retains its end unless further restricted.
- AvailabilityEndUtc: The contribution may contain only instants strictly
  before this bound. A valid window is intersected with this bound;
  a resulting empty intersection contributes nothing.
- OccurrenceCount: The accepted prefix of valid logical occurrences
  continues to be determined before temporal clipping and exception
  subtraction. Removed or shortened windows produce no substitute dates.

### Consequences

- Good, because a last start and a hard end remain unambiguously expressible individually and together.
- Good, because time bounds, exception subtraction, and union do not subsequently refill the selected Count prefix.
- Good, because both bounds consume shared comparison/interval operations and require no second calendar engine.
- Bad, because users must distinguish two different optional bound roles.
- Bad, because a hard availability end can shorten windows already in progress, whereas a start-only bound permits availability after the bound.

### Confirmation

Documentation checks cover acceptance of D-012, this record's accepted status,
primary sources, finite examples, and consistent references. The following
domain acceptance tests apply to the Graph implementation. Each table row or
parameter assignment identifies a separate test with exactly one
Arrange/Act/Assert sequence.

All table times are UTC; date examples use 2026. Where no date is named,
values lie on the same synthetic day. Unmentioned bounds are unset.
Windows are already valid under the accepted contracts unless a case
explicitly concerns checking their errors.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| RB-001 | Window October 30, 2026 22:00 through October 31 02:00; last-start bound October 31 00:00. | Determine the bounded rule contribution. | The entire original window is preserved through 02:00. |
| RB-002 | Same window; instead availability end October 31 00:00. | Determine the rule contribution. | Window October 30 22:00 through October 31 00:00; 00:00 itself excluded. |
| RB-003 | Window 09:00 through 11:00; last-start bound 09:00. | Apply the bound. | The entire window remains; equality of the start is permitted. |
| RB-004 | Window start 09:00:01; last-start bound 09:00. | Apply the bound. | No contribution from this window; no shift to the bound. |
| RB-005 | Window 10:00 through 11:00; availability end 10:00. | Bound it. | Empty intersection, no contribution and no D-008 error. |
| RB-006 | Window 09:00 through 10:00; availability end 10:00. | Bound it. | Unchanged [09:00,10:00); equality does not include 10:00. |
| RB-007 | Last-start bound and availability end both 10:00; window start before or exactly at 10:00 as separate parameter cases. | Apply both bounds. | Earlier-starting windows can contribute through 10:00; a start exactly at 10:00 passes the start check but yields no positive intersection. |
| RB-008 | Last-start bound 11:00, availability end 10:00; window 09:00 through 12:00. | Qualify and bound the rule. | Valid independent upper bounds; result [09:00,10:00), no artificial error because of bound order. |
| RB-009 | Daily UTC windows October 30/31 and November 1, each 22:00 through 02:00 the next day; Count 2; last-start bound October 31 00:00. | Determine the contribution. | Only the October 30 window contributes; no third date as a substitute. |
| RB-010 | Same daily sequence, Count 2; availability end October 31 23:00. | Determine the contribution. | First window complete, second from 22:00 to 23:00; the third date remains excluded. |
| RB-011 | One fold date with [00:15,00:45) and [01:15,01:45), Count 1; last-start bound 00:30. | Bound the already paired date. | Only the first window remains; still one logical date, no re-pairing or recounting. |
| RB-012 | Same fold date, Count 1; availability end 00:30. | Bound it. | Only [00:15,00:30) remains; second window yields an empty intersection. |
| RB-013 | Explicitly selected outer window [00:15,01:45); last-start bound 00:30. | Bound the already formed window. | Entire outer window remains; no reinterpretation as corresponding windows after bounding. |
| RB-014 | Window [09:00,12:00), last-start bound 10:00; exception withdraws [09:00,11:00). | Bound and subtract the exception. | [11:00,12:00) remains; the start of a remaining fragment is not checked as a new occurrence start. |
| RB-015 | Rule A with availability end 10:00; rule B of the same edge supplies [11:00,12:00). | Union effective availability. | B's contribution remains effective; A bounds no other sources. |
| RB-016 | Required calendar resolution produces an unusable window to be rejected under D-008; an end bound is also set. | Evaluate the required candidate. | The original calendar error remains visible; no repair or general catch-and-skip through clipping. |
| RB-017 | Window 09:00 through 12:00, last-start bound 10:00; request only for 11:00 through 11:30. | Evaluate the requested portion. | Availability present; a query start after the start bound proves no emptiness. |
| RB-018 | Proof required for Count/coverage is incomplete at budget exhaustion. | Execute an exact request. | Existing distinguishable termination/budget outcome; no unsubstantiated ordinary NoRoute or claimed complete rule end. |
| RB-019 | Window [09:00,11:00), availability end 10:00, no other availability sources, departure 09:30, and one-hour traversal duration; AtDeparture or Throughout as separate parameter cases. | Evaluate the journey contract. | AtDeparture is not rejected solely because arrival is 10:30; Throughout does not meet the required continuous availability. Other journey conditions remain independent. |
| RB-020 | Structural request without temporal evaluation. | Execute the request. | No calendar expansion or new bounding configuration for this request. |

Finite window lists, direct UTC comparisons, endpoint minima, and interval
subtraction provide independent expected values. These calculations do
not replace provider, runtime, performance, or memory qualification of
the later library.

## Pros and Cons of the Options

### A: Support only an inclusive last-window-start bound

- Good, because a last permitted start is described independently of the window end.
- Good, because admitted windows can retain their original availability duration.
- Bad, because the rule can still supply availability after the bound instant.
- Bad, because a hard end to its contribution cannot be expressed with this bound.

### B: Support only an exclusive availability-end bound

- Good, because no contribution from this rule remains effective after the bound instant.
- Good, because intersection uses the existing half-open interval contract.
- Bad, because windows already started can be shortened at the bound.
- Bad, because a last start with an independently continuing window end cannot be expressed.

### C: Support separately named and independently optional start and availability bounds

- Good, because both concrete meanings are supported without interaction through a mode flag.
- Good, because only required bounds are set and all set bounds jointly restrict.
- Bad, because two roles must remain documented and distinguishable during mapping.
- Bad, because users must infer neither a hard time-range bound from a start bound nor a journey arrival deadline from an availability end.

## More Information

#### 1. Shared semantics and responsibility

Shared rule evaluation owns logical pattern order, the Count prefix,
and bound roles. Calendar resolution and selected
[window composition](D-007-calendar-window-boundary-composition.md)
supply the windows to check. [Pairing](D-010-calendar-ambiguous-boundary-pairing.md)
is preserved; start bounds are not applied beforehand to individual
local boundary candidates. Originally unusable generated windows retain
the [D-008 contract](D-008-unusable-generated-calendar-windows.md).

The mathematical contract for required valid logical occurrences in
pattern order is:

1. If Count N is set, only the first N valid logical occurrences belong
   to the selected prefix. Otherwise there is no count bound.
2. For each already selected valid window [s,e) in this prefix, when
   start bound L is set: s <= L. Otherwise this window is omitted.
3. When availability end E is set, e is replaced with min(e,E).
   Only s < min(e,E) yields a positive contribution.
4. Rule-bound exceptions subtract time ranges from the remaining
   contribution. The existing union then applies.

A fold date can thereby lose one of its windows without producing a
second date. Even a completely removed date remains part of the Count
prefix selected under D-012. It is not refilled. Exceptions do not move
the original window start relevant to step 2 to the start of a remaining
fragment.

This is a semantic order, rather than a demand for complete advance
expansion or validation of all N dates. Qualified direct calculations
and demand-driven procedures may skip candidates proven not to
contribute. This does not replace required prefix/coverage proofs or
basic parameter checks. Without an appropriate order/monotonicity proof,
a single start beyond a bound does not imply global exhaustion.

#### 2. Bounds, UTC timeline, and empty results

Both time roles use the agreed UTC timeline and its existing
conversion/precision. Comparisons use <= for the last start and < for
the availability end. An exclusive bound is not simulated by subtracting
a tick or microsecond. This introduces no new DateOnly/TimeOnly/offset
selection.

L and E are independent upper bounds, rather than a start/end pair of
a necessarily positive interval. L >= E therefore does not automatically
make a rule invalid. A bound before all possible contributions can
produce ordinarily empty availability; the rule and logical edge remain.
An empty intersection of a previously valid window is no new invalid
calendar generation and does not retroactively activate its error
strategy.

Unset bounds add no substitute bound, hidden search year, or fixed
expansion extent. Value ranges, budgets, and honest coverage remain
binding. Backward search and late query portions must also account
for admitted earlier-starting windows that extend into the requested
range.

#### 3. Contribution ownership, journey, and technical consolidation

The availability end restricts only this rule's contribution. It
terminates no graph instance, removes no edge, and clips no other rules
or concrete intervals of the same edge. A broader Availability.Withdraw
request retains its own accepted mutation contract.

The bound is no journey arrival deadline. With AtDeparture, a departure
before E can lead to arrival after E under the existing conditions.
Throughout checks the agreed continuous effective availability after
bounding and union of all contributions. Traversal durations, profiles,
waiting budgets, and explicit arrival deadlines remain unchanged.
The fixed availability duration form also first generates its declared
window; later intersection changes neither that definition nor the
edge's traversal duration.

The two roles are mapped unambiguously in technical mapping/API
consolidation. An unspecified UntilUtc is not silently retained with
changing meanings or as a dual alias. This requires no independent
second calendar evaluation or mandatory additional host tables or
columns. This decision changes no C# examples yet and is no already
executed migration. Ordinary structural graph evaluation consumes
neither role.

#### 4. Primary source and our product decision

RFC5545 section 3.3.10 defines UNTIL as inclusive and prohibits COUNT
and UNTIL together within the same rule. Section 3.6.1 defines an
inclusive start and exclusive end for VEVENT. The duration of recurring
instances is described separately. These separate contracts imply that
UNTIL does not automatically clip an admitted instance end.

The additional hard availability bound, its combination with a start
bound, and joint permission with Count are Graph's own accepted product
decisions. Application to already formed Graph windows instead of an
RFC start set is likewise explicit. This promises neither RRULE
compatibility nor an import/export path. No new library dependency
is introduced.

### Re-evaluation Triggers

- A concrete consumer needs a different, independent domain bounding contract.
- A new qualified rule type has no suitable window-start or contribution semantics.
- A provider/evaluation path cannot correctly prove the interaction of Count, bound intersection, and temporal coverage.
- A later interoperability requirement needs an explicit RFC mapping of the different bounds.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: After acceptance of D-012, developed the final calendar coordination topic with three options and recommendation C; a user decision is pending.
- 2026-10-29: Checked the primary source and domain counterexamples; explicitly distinguished count prefix, window pairing, contribution ownership, and journey deadlines.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: The user agrees with recommendation C: offer an inclusive last-window-start bound and exclusive availability end separately and independently optionally; set bounds, including Count, jointly restrict.

- 2026-10-29: Added the record to the standalone repository corpus; preserved sources and contract/case identifiers. Inclusion grants no new acceptance or implementation confirmation.
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-12-15: Linked the implementation and its tests; the decision is unchanged.

### Implementation References

- [GraphRecurrenceBounds](../../src/Doka.Graph/Recurrences/GraphRecurrenceBounds.cs),
  [CalendarRecurrenceRangeSource](../../src/Doka.Graph/Recurrences/CalendarRecurrenceRangeSource.cs),
  [GraphRecurrenceContribution](../../src/Doka.Graph/Recurrences/GraphRecurrenceContribution.cs)
  implement the end bounds and their effect on a window.
- [CalendarBoundsTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarBoundsTests.cs) check it against the cases above.

### Sources

- [RFC 5545 section 3.3.10, inclusive UNTIL and COUNT combination restriction](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.10) (primary source; retrieved 2026-10-29).
- [RFC 5545 section 3.6.1, VEVENT start and end boundaries](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.6.1) (primary source; retrieved 2026-10-29).
- [RFC 5545 section 3.8.5.3, recurring instance duration](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.8.5.3) (primary source; retrieved 2026-10-29).
