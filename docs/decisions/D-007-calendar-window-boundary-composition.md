---
id: D-007
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Explicit local-boundary or elapsed-duration forms for calendar availability windows"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-007 -- Compose calendar windows through explicit boundary or duration forms

## Context and Problem Statement

The accepted [gap contract](D-006-calendar-nonexistent-local-times.md)
explicitly offers skipping, shifting by the gap duration, the first valid
instant, and errors per calendar rule. This does not yet determine the
meaning of the two boundaries of a resulting availability window.

A daily window from 01:30 to 03:30 local time and a daily occurrence
starting at 01:30 for two actually elapsed hours express different
intentions. With a clock jump from 02:00 to 03:00, the first window lasts
one hour. The second ends at 04:30 local time.

Even an already accepted gap strategy does not determine composition by
itself. If the missing start of [02:30,03:15) is shifted by the gap
duration to 03:30 while the end remains 03:15, the resolved boundaries
are reversed. An occurrence anchored solely at the start with an explicit
45-minute duration instead ends at 04:15.

The choice concerns the calendar availability definition. It is a real
new behavioral decision. All forms ultimately deliver the same half-open
UTC availability windows to the shared consumers. A journey's edge
traversal duration remains independent.

## Decision Drivers

- Express local opening/access times and fixed elapsed availability durations unambiguously.
- Avoid silently replacing a rule's meaning during a clock transition.
- Reuse accepted gap strategies and the shared UTC/interval foundation.
- Avoid artificially repairing invalid boundary pairs.
- Keep sources, data roles, and responsibilities clear without introducing a second calendar engine.
- Keep ordinary graph operation and UTC periods independent of optional calendar work.

## Considered Options

- A: Calendar windows always use two local boundaries
- B: Calendar windows always use a local start and fixed elapsed duration
- C: Offer both calendar window forms explicitly

## Decision Outcome

Chosen option: "C: Offer both calendar window forms explicitly", because
local end times and fixed elapsed duration express two meaningful domain
intentions. Representing them explicitly preserves the meaning of the
input and allows shared resolution/interval components.

The user accepted C: local start/end boundaries and a start plus fixed
elapsed duration are explicit forms. Under C, the form is determined
from the explicit rule definition. There is no implicit switch between a
boundary pair and duration, and no automatic fallback to preserving the
duration if the boundary pair becomes invalid.

### Consequences

- Good, because local end times and fixed real availability durations both remain precisely representable.
- Good, because the same calendar/time zone foundation and the same downstream UTC window consumers can be used.
- Good, because an end clock time is not also a hidden duration specification.
- Bad, because users must determine the definition form that fits their domain.
- Bad, because form, mapped data roles, and errors must align unambiguously; input with contradictory end and duration specifications is not self-explanatory.

### Confirmation

Documentation checks must cover the accepted statuses of D-006 and this record,
sources, and exact example calculations. The following acceptance tests apply to
the Graph implementation. Each row or parameter assignment produces a separate
test with one Arrange/Act/Assert sequence.

On the date considered, the synthetic test zone jumps at 01:00 UTC from
offset +01:00 to +02:00. The local interval [02:00,03:00) is missing.
All times concern the same day unless another day is explicitly named.
The examples require neither a machine time zone change nor a real
system clock transition.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| CW-001 | Boundary form [01:30,03:30), both boundaries unambiguous. | Resolve the occurrence window. | UTC [00:30,01:30), one actually elapsed hour. |
| CW-002 | Duration form, local start 01:30, explicit duration two hours. | Resolve the occurrence window. | UTC [00:30,02:30), local [01:30,04:30), exactly two hours. |
| CW-003 | Boundary form [02:30,03:15), shifting by the gap duration. | Resolve both declared local boundaries. | UTC start 01:30 is after UTC end 01:15; no positive valid window. The error/skip consequence will be determined separately. |
| CW-004 | Duration form, local start 02:30, 45 minutes, shifting. | Resolve the start and add the duration in UTC. | UTC [01:30,02:15), local [03:30,04:15), exactly 45 minutes. |
| CW-005 | Boundary form [02:30,03:15), first valid instant. | Resolve both declared local boundaries. | UTC [01:00,01:15), local [03:00,03:15), 15 minutes. |
| CW-006 | Duration form, local start 02:30, 45 minutes, first valid instant. | Resolve the start and add the duration in UTC. | UTC [01:00,01:45), local [03:00,03:45), 45 minutes. |
| CW-007 | Boundary form [02:10,02:40), first valid instant. | Resolve both declared local boundaries. | Both UTC boundaries 01:00, empty result. No hidden restoration of 30 minutes. The consequence will be determined separately. |
| CW-008 | Boundary form [01:45,02:15), shifting by the gap duration. | Resolve both declared local boundaries. | UTC [00:45,01:15), local [01:45,03:15), 30 minutes; a gap affecting only the end remains accounted for. |
| CW-009 | Boundary form starts the previous day at 23:00 and ends on the transition day at 03:00; day change explicitly declared. | Resolve complete local date/time boundaries. | UTC [previous day 22:00,01:00), three hours; no ordering by clock time alone and no implicit guessing of the end date. |
| CW-010 | Duration form, start 01:45 and 30 minutes. | Resolve the start and add the duration in UTC. | UTC [00:45,01:15), local end 03:15; no second resolution of a fictitious local end 02:15. |
| CW-011 | Separate cases: boundary form with a declared start or end time in the local gap; duration form with a start time in the gap; skipping selected. | Evaluate the affected occurrence candidate. | Occurrence omitted; no substitute duration or structural edge deletion. |
| CW-012 | Separate cases as in CW-011, but with the error strategy. | Evaluate the affected candidate. | Distinguishable calendar error from the local resolution actually needed; do not disguise it as ordinary NoRoute. |
| CW-013 | Duration form with zero or negative availability duration, each a separate parameter case. | Qualify the rule for its window form. | No valid positive availability window; the zero allowed for edge traversal durations is not adopted as an availability window. |
| CW-014 | Structural request without a calendar source. | Execute the request. | No window form, end calculation, or calendar resolution consumed. |

The UTC values are independently derived from the explicit offsets.
The verification calculation is neither an executed calendar engine nor
DB/EF qualification. Probes with jumps other than one hour, value-range
boundaries, and the fold strategies accepted later will be added during
their concrete qualification. No hardware- or load-dependent performance
gates are introduced.

## Pros and Cons of the Options

### A: Calendar windows always use two local boundaries

- Good, because a local opening or access period retains its specified start and end unless the resolution strategy explicitly replaces them.
- Good, because existing declared start/end roles directly have this meaning.
- Bad, because the same local window specification can have a different real duration on transition days.
- Bad, because resolution can make boundaries coincide or reverse their order.
- Bad, because a fixed elapsed availability duration cannot be expressed directly as such.

### B: Calendar windows always use a local start and fixed elapsed duration

- Good, because the availability duration is preserved unambiguously in time after successful start resolution.
- Good, because only the local start is resolved; the end is produced on the shared UTC timeline.
- Bad, because a domain-defined fixed local closing time is not preserved across a clock transition.
- Bad, because reinterpreting a local end specification as an assumed duration would change its intention; this option needs an explicit duration source.

### C: Offer both calendar window forms explicitly

- Good, because both concrete calendar intentions are representable without giving one field contradictory meanings.
- Good, because start resolution and UTC/interval operations retain shared responsible components.
- Good, because failed boundary resolution triggers no hidden switch of definition form.
- Bad, because rule authors must distinguish between local end time and elapsed duration.
- Bad, because qualification needs a clear form/role contract; selection without a matching data source is incomplete.

## More Information

#### 1. Accepted form contracts

| Form | Authoritative specifications | Resolution | Preserved intention |
| --- | --- | --- | --- |
| Local boundary pair | Local start, local end, and explicit day relationship in the rule's time zone. | Resolve both required local values to UTC according to the accepted strategies. | The declared local boundaries, with the selected substitutions. No guarantee of constant real duration. |
| Start plus fixed duration | Local start in the rule's time zone and explicit positive availability duration. | Resolve the start to UTC; determine the end by adding this duration on the UTC timeline. | Actually elapsed duration. The local representation of the end can differ. |

The second form contains no additional authoritative local end time.
The first derives no hidden fixed duration from its nominal clock-time
difference. The later API and role mapping should express this
distinction unambiguously with types. No concrete new C# type, flag,
or storage contract is prescribed yet.

The duration is a fixed timespan on the agreed timeline, neither a
variable calendar period such as a month nor an implicit edge traversal
duration. A separate duration source for journeys retains its existing
contract, including permitted zero values.

Skipping a required local boundary omits the corresponding occurrence.
A failed required resolution becomes visible according to the selected
error strategy. An end boundary calculated from UTC plus duration is
already an instant and is not passed through a gap strategy again as
local input.

The optional additional form requires no second calendar engine,
scheduler, or different graph core. An occurrence's form remains part
of its qualified definition. No low measured overhead is claimed
without an implementation.

#### 2. Separate subsequent decisions

For empty or reversed generated boundary pairs, it remains to be decided
whether to skip the occurrence or end its evaluation with an error.
Until then, boundaries are neither swapped nor artificially extended,
the form is not changed, and no valid window is claimed. Stored input
intervals retain their accepted nonempty/error rule; it does not
automatically determine the semantics of every candidate produced by
calendar expansion.

Repeated local clock times and pairing multiple resolved start/end
candidates also remain explicit subsequent topics. The offering here
invents no Cartesian product of all boundary pairs, automatic day
shift, or counting definition.

#### 3. Primary sources and our derivation

Microsoft documents that local date arithmetic does not automatically
account for time zone transitions. For time zone-aware time addition,
it shows conversion to UTC, addition, and subsequent representation in
the time zone. Noda Time separates fixed timeline arithmetic from
calendar arithmetic. This supports the mathematical distinction between
the forms offered here, without requiring a new type system.

RFC5545 distinguishes exact and nominal durations for recurring
components. In particular, DTEND/DUE use repeated exact duration there;
no direct RFC justification for our local start/end form is claimed
from this. Choice C is Graph's own contract decision and is accepted.
The sources establish neither a Noda Time dependency nor an RFC
import/export commitment.

### Re-evaluation Triggers

- A concrete calendar source needs a different domain-specific window form.
- Further gap/fold/skip qualification reveals ambiguity in an offered form.
- A provider/mapping binding cannot preserve the declared time, duration, or boundary meaning.
- A concrete interoperable data exchange requires a separate standard mapping.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: After acceptance of the four gap strategies, developed three options for window composition; recommendation C is not yet accepted.
- 2026-10-28: Checked primary sources and synthetic offset calculations; executed no calendar or Graph implementation.
- 2026-10-28: Status changed from proposed to accepted.
- 2026-10-28: The user accepted C: local start/end boundaries and a start plus fixed elapsed duration as explicit forms. Handling empty or reversed generated windows follows separately.

- 2026-10-29: Added the record to the standalone repository corpus; preserved sources and contract/case identifiers. Inclusion grants no new acceptance or implementation confirmation.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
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

- [GraphCalendarWindow](../../src/Doka.Graph/Recurrences/GraphCalendarWindow.cs),
  [CalendarWindowComposer](../../src/Doka.Graph/Recurrences/CalendarWindowComposer.cs)
  implement the two window forms and their composition.
- [CalendarWindowCompositionTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarWindowCompositionTests.cs) and
  [CalendarGeneratedWindowTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarGeneratedWindowTests.cs) check it against the cases above.

### Sources

- [Microsoft: Performing arithmetic operations with dates and times](https://learn.microsoft.com/en-us/dotnet/standard/datetime/performing-arithmetic-operations) (primary source; retrieved 2026-10-28).
- [Noda Time 3.2: Date and time arithmetic](https://nodatime.org/3.2.x/userguide/arithmetic) (primary source; retrieved 2026-10-28).
- [RFC 5545 section 3.8.5.3, recurrence rules](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.8.5.3) (primary source; retrieved 2026-10-28).
