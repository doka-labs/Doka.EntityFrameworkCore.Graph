---
id: D-012
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Logical occurrence unit and counting stage for bounded UTC-periodic and calendar availability rules"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-012 -- Count generated logical recurrence occurrences before exceptions

## Context and Problem Statement

A recurrence rule can include a positive occurrence count. Monthly rules
on the 31st can omit months. After [fold selection](D-009-calendar-ambiguous-local-times.md)
and [window pairing](D-010-calendar-ambiguous-boundary-pairing.md), a local
calendar position can yield multiple UTC windows. Exceptions can remove
a validly generated window completely or split it into multiple parts.
Conversely, the already agreed union can join multiple contributions
into a single visible availability segment.

Pattern positions, validly generated logical occurrences, and occurrences
remaining after exceptions are therefore different counting units. The
number of visible result segments describes no stable occurrence count.
The decision concerns optional recurrence sources, rather than edge
count, path length, or result counting in a graph query.

Handling missing days is accepted in
[D-011](D-011-calendar-missing-target-days.md). This record uses it and
the already accepted clock-time/window strategies; their selection is
not reopened.

## Decision Drivers

- An unambiguous logical counting unit for UTC periods and calendar rules.
- Distinguish omission, substitution, multiple windows, and errors transparently.
- Allow exception adjustments without unintentionally bringing later dates forward.
- Preserve rule-wide bounds independent of the query portion.
- Clearly separate shared rule evaluation, exception processing, and union logic.
- Require no complete advance expansion, persistent occurrence storage, or new configuration axis solely for counting.
- Preserve value ranges, budgets, and temporal proofs for sparse or empty patterns.

## Considered Options

- A: Count pattern positions including omitted occurrences
- B: Count valid generated logical occurrences before exceptions
- C: Count logical occurrences that retain availability after exceptions

## Decision Outcome

Chosen option: "B: Count valid generated logical occurrences before exceptions", because
this makes the count bound the validly generated rule contribution without
an exception producing later substitute dates. The counting unit remains
independent of window fragments and subsequent union.

The user accepted B. B counts a logical pattern match exactly once if
at least one valid positive UTC window remains after date/clock-time
resolution, selected pairing, and window validation. Rule-bound exception
subtraction and the existing union follow afterward.

A completely skipped pattern match consumes no count. A valid substitute
date consumes one unit. A valid occurrence that is later completely
excluded still consumed one unit; it is not replaced by a later date.

### Consequences

- Good, because a rule date with two UTC windows or multiple exception fragments produces no artificial additional occurrences.
- Good, because exception data does not extend the selection of later rule dates.
- Good, because the counting rule can be defined at one shared stage and consumed by all evaluation paths.
- Bad, because Count guarantees neither the number of dates usable after exceptions nor the number of visible segments.
- Bad, because skipped candidates can make proving a bounded prefix more involved than merely counting pattern positions.

### Confirmation

Documentation checks cover acceptance of D-011, this record's accepted status,
primary sources, worked examples, and consistent references. The following
domain acceptance tests apply to the Graph implementation. Each row or parameter
assignment identifies a separate test with exactly one Arrange/Act/Assert
sequence.

The month examples use UTC, positive windows from 09:00 to 10:00, and
a rule start before the first named January date. UntilUtc is not set
in these examples. Synthetic window fixtures at the shared counting
interface test grouping and do not replace integrated tests of the
accepted local resolution.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| RC-001 | Monthly on the 31st, omission, Count 3, start January 2026. | Determine the bounded rule contribution. | Three logical occurrences: January 31, March 31, May 31; February and April consume no unit. |
| RC-002 | Monthly on the 31st, last valid day, Count 3, start January 2026. | Determine the rule contribution. | January 31, February 28, March 31; each valid substitute counts once, no permanent pattern shift. |
| RC-003 | Rule from RC-001; an exception removes the complete March date. | Determine the effective contribution after exception subtraction. | January and May remain; no July date brought forward. The rule generated three occurrences. |
| RC-004 | One valid occurrence from 09:00 to 12:00, Count 1; exception from 10:00 to 11:00. | Determine the effective contribution. | Two remaining windows of the same occurrence; consumed count still 1. |
| RC-005 | One logical fold date yields the two valid UTC windows from 00:15 to 00:45 and 01:15 to 01:45; Count 1. | Determine the rule contribution. | Both windows belong to the first occurrence; Count 1 cuts off neither solely because of the window count. |
| RC-006 | Qualified resolution of a pattern match yields one valid and one unusable window candidate skipped under D-008. | Count the pattern match. | One unit because a valid window remains; no blanket removal of its partner. |
| RC-007 | First pattern match is completely skipped; second yields a valid window; Count 1. | Determine the required prefix. | Only the second pattern match consumes the first unit. |
| RC-008 | A required pattern match has one valid window partner and one partner to be rejected under the selected error strategy. | Evaluate the pattern match. | Appropriate error; the valid partner does not hide it and no successful partial date is produced. |
| RC-009 | Two valid UTC-periodic occurrences from 09:00 to 11:00 and 10:00 to 12:00; Count 2. | Union the rule contribution. | One visible segment from 09:00 to 12:00, still two counted occurrences. |
| RC-010 | Two different logical pattern positions yield identical UTC windows after qualified resolution; Count 2. | Count and then union. | Two units before union, one effective window; no new edge or persistent occurrence ID. |
| RC-011 | Rule from RC-001; separate queries only for May or July 2026. | Determine the respective portion. | May contains the third date; July contains none. The counter does not restart per request. |
| RC-012 | UTC period with first window on January 1, daily interval, Count 3; an exception removes January 2. | Determine the effective contribution. | First and third dates remain; January 4 is not brought forward. |
| RC-013 | Count 0 or negative, or unset Count; each a separate parameter case. | Qualify the rule. | Nonpositive set values are invalid; an unset Count adds no count bound. Other bounds and budgets remain intact. |
| RC-014 | A valid pattern provably has no valid occurrences in the specified range after selected omission. | Evaluate this finite range. | Provable emptiness for this range; no unbounded continued search solely to fill Count and no claim about an unproven future. |
| RC-015 | Required rule-wide prefix proof is incomplete when a budget is reached. | Execute an exact request. | Appropriate existing termination/budget outcome; no claim of ordinary emptiness or proven exhaustion of the count. |
| RC-016 | Count 1, first valid date, only afterward a candidate with an evaluation-dependent error. | Evaluate the contribution bounded by Count. | The later candidate that is no longer required is not evaluated solely for further expansion. Invalid basic parameters remain definition errors. |
| RC-017 | Two independent rules of the same edge, each with Count 1 and overlapping windows. | Union both contributions. | Each rule consumes its own unit; no shared edge/graph quota. |
| RC-018 | Structural graph request without temporal evaluation. | Execute the request. | No recurrence expansion or occurrence counting for this request. |

Expected data can be checked using Gregorian month lengths, finite
occurrence lists, and independent interval subtraction. Such calculations
are no provider, runtime, performance, or memory qualification of the
library.

## Pros and Cons of the Options

### A: Count pattern positions including omitted occurrences

- Good, because the count directly bounds N pattern positions, even if their resolution produces nothing.
- Good, because, for example, the first three monthly positions yield a clear finite candidate range.
- Bad, because Count 3 for monthly on the 31st can yield only two valid occurrences even before exceptions.
- Bad, because a calendar gap consumes the count even though no usable rule contribution was generated.

### B: Count valid generated logical occurrences before exceptions

- Good, because skipped candidates do not appear as successfully generated rule dates.
- Good, because exception subtraction and union do not retroactively change the generating rule's bound.
- Bad, because users must distinguish generated occurrences from availability remaining after exceptions.
- Bad, because proving N valid dates can require considering more than N pattern positions.

### C: Count logical occurrences that retain availability after exceptions

- Good, because completely excluded dates are not counted toward the requested number of remaining dates.
- Good, because an explicit quota after exception subtraction would be representable; partially remaining dates would still count only once.
- Bad, because adding an exception can bring later dates forward and extend the effective series.
- Bad, because the generation bound now depends on exception data and complete proof of it.

## More Information

#### 1. Counting unit and responsibility boundary

A logical occurrence here is a position in the ordered native rule
sequence whose selected resolution yields at least one valid window.
It is no additional graph edge, result segment, or new host entity that
must be stored persistently. Shared rule evaluation owns this unit and
its count. Time zone and window resolution supply the qualified windows;
only afterward do exceptions subtract time ranges from their rule's
contribution.

For a calendar position, B specifies:

| Result before exceptions | Consumption |
| --- | --- |
| Missing day, gap, or unusable windows completely skipped. | 0 |
| Valid pattern day or valid substitute/shifted date. | 1 |
| Both fold windows or a valid partner remaining after omission. | 1 |
| Error under the explicitly selected strategy. | No successful counting step; error remains visible. |
| Valid occurrence only afterward completely removed or split by an exception. | Unchanged 1 |

The rule's pattern order determines prefix selection. Multiple UTC
windows are not reinterpreted as new pattern positions. Even identical
windows from different logical positions remain separate counting units
before union. This is a deliberate Graph definition, rather than full
RFC set semantics.

For UTC periods, each validly generated period step corresponds to one
unit. The valid FirstWindow is the first unit. Calendar rules count in
pattern order from the start determined by the rule definition. A phase
anchor is not counted as a date of its own merely because it is an
anchor; it must yield a valid pattern match. The counting rule invents
no new anchor semantics.

#### 2. Finite example for all alternatives

Monthly on the 31st, skip missing days, Count 3, start January 2026;
an exception removes the March date completely. Without UntilUtc:

| Option | Selected or counted sequence | Effective after exception |
| --- | --- | --- |
| A | Pattern positions January, February, March; February produces nothing. | January 31. |
| B | Valid dates January 31, March 31, May 31. | January 31 and May 31. |
| C | Valid dates not completely excluded: January 31, May 31, July 31. | January 31, May 31, and July 31. |

C is a different domain contract. The recommendation against it follows
from the effect of exceptions on later dates, rather than a claimed
general unmaintainability of multiple supported cases. Without a specific
consumer need, no additional public counting mode is recommended.

#### 3. Rule-wide bound and honest proof

The positive count applies to the entire relevant rule, rather than
anew per graph query, page, time range, search direction, or consumer.
Different rules retain their own bounds even when their contributions
are subsequently unioned. A later query range needs appropriate proof
of whether its dates still lie in the counted prefix. Qualified direct
calculation or bounded prefix procedures may replace complete
enumeration; this decision requires neither persistent count metadata
nor a full scan by default.

Count is an upper bound, not a guarantee of N effective dates.
Exceptions, other declared bounds, and the representable value range
can reduce the effective set. A pattern with no or rare valid matches
must not trigger an unbounded search loop to fill the count. Provable
emptiness or exhaustion, the end of the value range, and budget
termination retain their distinguishable existing contracts; an unproven
future is not proved as NoRoute.

After Count is reached, further pattern matches no longer needed are
not expanded solely for this rule. Invalid basic parameters continue
to be qualified independently. Selected error strategies in a still
required prefix remain errors. The effect of UntilUtc and combination
of both bounds remain the subsequent final calendar topic; the counting
definition anticipates no start bound, clipping bound, or equality rule
for it.

#### 4. Primary sources and our decision

RFC5545 section 3.3.10 counts DTSTART as the first occurrence. Under
Verified Erratum 4271, invalid generated dates are skipped and not
counted; nonexistent local times instead follow section 3.3.5. Section
3.8.5.3 generates the set from RRULE/RDATE and then subtracts EXDATE.
This composition implies bounding before exceptions, without automatic
replacement of removed dates.

The unit of a logical Graph pattern match, particularly both fold
windows as one unit, remains our own accepted product decision.
AnchorUtc is no implicit RFC DTSTART. Graph promises neither native
RRULE compatibility nor the full RFC duplicate semantics. No parser
or new dependency is introduced.

### Re-evaluation Triggers

- A concrete consumer requires an explicit quota after exception subtraction or by pattern position.
- A new qualified calendar family has no unambiguous logical pattern order.
- Detailed UntilUtc design reveals a contradiction with the clearly separated counting unit.
- A provider/evaluation path cannot correctly prove the rule-wide prefix or its coverage.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: After acceptance of D-011, developed three counting contracts with recommendation B; a user decision is pending.
- 2026-10-29: Checked RFC5545 and Verified Erratum 4271 as primary sources; explicitly distinguished window grouping and order as Graph's own definition.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: The user agrees with recommendation B: count validly generated logical occurrences before exception subtraction; multiple windows of the same date count once, excluded dates are not replaced by later ones.

- 2026-10-29: Added the record to the standalone repository corpus; preserved sources and contract/case identifiers. Inclusion grants no new acceptance or implementation confirmation.
- 2026-11-29: Confirmed by the Release runs of this date with SDK 10.0.404 and
  runtime 10.0.15 on the committed code: all ten test projects in default
  selection with no failures; the explicit Load, Comparison, Study and
  ContainerStartup lanes (117 native and 350 portable cases) with no failures;
  the native suite in six engine processes on MariaDB 10.11, 11.4, 11.8 and 12.3
  and MySQL 8.4 and 9.7 with no failures; all six portable targets with no
  failures; a JetBrains inspection run with no findings; and a package audit
  with no known vulnerable packages. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-12-15: Linked the implementation and its tests; the decision is unchanged.

### Implementation References

- [GraphRecurrenceBounds](../../src/Doka.Graph/Recurrences/GraphRecurrenceBounds.cs),
  [CalendarOccurrenceCursor](../../src/Doka.Graph/Recurrences/CalendarOccurrenceCursor.cs),
  [UtcPeriodOccurrenceCursor](../../src/Doka.Graph/Recurrences/UtcPeriodOccurrenceCursor.cs)
  implement the occurrence count and its proof.
- [CalendarCountTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarCountTests.cs) check it against the cases above.

### Sources

- [RFC 5545 section 3.3.10, recurrence rule value and count](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.10) (primary source; retrieved 2026-10-29).
- [RFC 5545 section 3.8.5.3, recurrence-set composition and exclusions](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.8.5.3) (primary source; retrieved 2026-10-29).
- [RFC 5545 verified technical erratum 4271](https://www.rfc-editor.org/errata/rfc5545) (primary source; retrieved 2026-10-29). The authoritative entry is 4271, marked Verified.
