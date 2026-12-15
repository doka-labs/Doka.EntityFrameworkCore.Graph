---
id: D-009
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Explicit treatment of ambiguous local times in calendar recurrence rules"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-009 -- Resolve ambiguous local recurrence times explicitly

## Context and Problem Statement

When the local clock moves backward, the same local value can correspond
to two different UTC instants. If the clock moves back from 03:00 to
02:00, a local pattern time of 02:30 can occur once before and once
after this transition.

The already accepted contracts concern
[nonexistent local times](D-006-calendar-nonexistent-local-times.md),
[two explicit window forms](D-007-calendar-window-boundary-composition.md),
and [unusable generated windows](D-008-unusable-generated-calendar-windows.md).
None of these contracts automatically decides the selection between
two valid UTC mappings of the same local clock time.

This question concerns a local time value within an optional calendar
rule. Composing ambiguous start/end boundaries into complete windows
remains a separate subsequent topic. UTC periods and ordinary structural
graph operation do not need this selection.

## Decision Drivers

- Distinguish the earlier and later real instants unambiguously.
- Allow both possible instants to be preserved for suitable availability intentions.
- Handle ambiguity explicitly rather than through system or library defaults.
- Maintain time zone resolution centrally and separate it from window pairing and graph traversal.
- Use neither unchecked offset order, daylight saving time labels, nor a one-hour constant as a domain rule.
- Preserve edge identity and shared UTC/interval semantics.

## Considered Options

- A: Always select the earlier UTC candidate
- B: Always select the later UTC candidate
- C: Each calendar rule explicitly selects its ambiguity strategy

## Decision Outcome

Chosen option: "C: Each calendar rule explicitly selects its ambiguity strategy", because
earlier, later, both candidates, and an explicit error represent different
domain intentions. The local pattern time alone decides none of them.
All strategies can use the same central mapping step without requiring
separate calendar engines.

The user accepted C. One of the four strategies is selected explicitly
per calendar rule, without an implicit default. Earlier and later refer
to chronological UTC order; both returns both valid UTC candidates for
this ambiguous local value.

### Consequences

- Good, because different calendar intentions are preserved under an unambiguous shared resolution contract.
- Good, because the ordinary clock time is not permanently shifted and no new edge identity is created.
- Good, because selection is independent of the technical offset order.
- Bad, because calendar authors need another explicit behavior specification.
- Bad, because both candidates affect the still-to-be-defined pairing of local window boundaries and later occurrence counting.

### Confirmation

Documentation checks cover acceptance of D-008 and this record, sources, and the
distinction between UTC candidates and complete windows. The following
acceptance tests apply to the Graph implementation. Each row and parameter
assignment forms a separate test with one AAA sequence.

The synthetic test zone changes at 01:00 UTC from +02:00 to +01:00.
Locally, the clock moves back from 03:00 to 02:00; [02:00,03:00) occurs
twice. All clock times refer to the same test day. This assumes neither
a specific location nor a machine time zone transition.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| CF-001 | Local value 02:30, earlier strategy. | Resolve the value in the declared zone. | Exactly 00:30 UTC; the candidate with the later UTC instant is not also returned. |
| CF-002 | Local value 02:30, later strategy. | Resolve the value. | Exactly 01:30 UTC. |
| CF-003 | Local value 02:30, both strategy. | Resolve the value. | Both UTC candidates 00:30 and 01:30 without duplicates; no additional original edge. |
| CF-004 | Local value 02:30, error strategy. | Resolve the required local value. | Distinguishable ambiguity error; no implicit choice of earlier, later, or omission. |
| CF-005 | Unambiguous local time 01:30; each strategy as a separate parameter case. | Resolve the local value. | Exactly 23:30 UTC on the previous day for all strategies, including error. An unambiguous time is no ambiguity error. |
| CF-006 | Different synthetic zone: change at 01:00 UTC from +02:00 to +01:30, local backward transition from 03:00 to 02:30; local value 02:45, both selected. | Resolve the value. | 00:45 and 01:15 UTC, 30 minutes apart; no built-in one-hour backward transition. |
| CF-007 | Duration form: local start 02:30, explicit 20-minute availability duration, both selected. | Resolve candidates and add the duration in UTC for each start. | Windows [00:30,00:50) and [01:30,01:50) UTC for the same logical edge; no automatic bridging of the gap between them. |
| CF-008 | Required local value 02:30, error fold strategy; D-008 omission selection present. | Evaluate the candidate. | Ambiguity error remains an error. The policy for already resolved unusable windows is no general exception filter. |
| CF-009 | Test setup offers both possible offsets in reversed orders; earlier/later as separate strategy parameters. | Determine both actual UTC candidates and select according to the strategy. | Earlier remains 00:30, later remains 01:30 UTC regardless of array order. |
| CF-010 | Structural request without calendar evaluation. | Execute the request. | No fold resolution, offset list, or candidate pairing consumed. |

The offsets provide independent integer calculations for the examples. The
subsequent pairing decision receives its own acceptance tests rather than
claiming arbitrary complete windows from two sets of boundary candidates here.

## Pros and Cons of the Options

### A: Always select the earlier UTC candidate

- Good, because each required ambiguous local time yields exactly one specific UTC instant.
- Good, because this matches the first explicit DATE-TIME selection in RFC5545 section 3.3.5 on this point.
- Bad, because the later possible instant for this local pattern time is not offered.
- Bad, because applications can select neither both instants nor explicit error handling.

### B: Always select the later UTC candidate

- Good, because applications intending the later repetition receive precisely that instant.
- Good, because selection is chronologically unambiguous for the individual required local value.
- Bad, because the earlier possible instant is not offered.
- Bad, because applications cannot express another domain-specific treatment of ambiguity.

### C: Each calendar rule explicitly selects its ambiguity strategy

- Good, because earlier, later, both, and error remain explicit domain decisions.
- Good, because the shared UTC mapping step and downstream interval foundation are reused.
- Bad, because calendar authors must specify the appropriate strategy explicitly.
- Bad, because selecting both candidates for local boundary pairs needs an additional unambiguous window pairing rule.

## More Information

#### 1. Accepted strategies and UTC order

| Strategy | Local test value 02:30 | Domain intention | Consequence |
| --- | --- | --- | --- |
| Earlier | 00:30 UTC, with offset +02:00. | Use the first real counterpart of the pattern time. | Second possible counterpart omitted. |
| Later | 01:30 UTC, with offset +01:00. | Use the second real counterpart. | First possible counterpart omitted. |
| Both | UTC candidates 00:30 and 01:30. | Explicitly preserve both real counterparts. | Window composition and counting need their own contracts. |
| Error | Ambiguity error during required resolution. | Make no implicit selection without an unambiguous local time. | Affected calendar evaluation can fail. |

Candidates are derived from the declared zone. Their actual UTC values
determine earlier and later. Index 0 of an offset array, labels such as
daylight saving time/standard time, or an assumed one-hour difference
cannot replace this contract. An unambiguous local time yields exactly
its one instant even when the error strategy is selected. Nonexistent
local times remain the responsibility of the accepted gap strategy
from D-006.

The selection belongs once to the qualified calendar rule, rather than
as a new required specification in every graph query. A repetition
creates no new structural edge. Edge identity, UTC input conversion,
and the actual edge traversal duration remain independent.

#### 2. Effects on the two window forms

For a start plus fixed elapsed duration, each selected start candidate
produces its own end date through UTC addition. The existing set/union
semantics must then be applied to valid windows of the same edge.
A resulting window is not split into two candidates again solely
because of its local representation.

For local start/end boundaries, both boundary values can be ambiguous.
For example, 02:15 maps to {00:15,01:15} UTC and 02:45 to {00:45,01:45}
UTC. The two same-side 30-minute windows, a spanning 90-minute window,
and a reversed pair are different possible combinations. Preserving both
candidates therefore does not automatically mean the Cartesian product
of all boundaries. The permitted pairing is defined in the subsequent
individual topic.

Occurrence count, exceptions, and bounds are not predetermined by this
selection. Two UTC candidates are not yet an agreed counting unit.
Ordinary graph operations without calendar sources need no fold strategy.

#### 3. Sources and our product decision

Microsoft describes multiple possible UTC offsets for ambiguous local
times and states that array order is undefined. Noda Time distinguishes
earlier, later, and failing resolution; MapLocal supplies complete
information about zero, one, or two mappings. These sources substantiate
the candidates and real strategies. Shared selection per Graph calendar
rule remains our own accepted behavioral decision.

RFC5545 section 3.3.5 selects the first counterpart for an explicit
ambiguous DATE-TIME value. This establishes no obligation to prescribe
that selection globally for Graph's own typed rule language. Graph
promises no general RFC import compatibility. The library sources
establish no new package dependency.

### Re-evaluation Triggers

- A concrete calendar consumer needs another domain-justified treatment of ambiguity.
- Subsequent window pairing or the counting definition reveals a contradiction with candidate selection.
- A qualified time zone/provider binding does not supply the required valid UTC candidates.
- A separate interoperability commitment requires a more narrowly specified standard mapping.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: After acceptance of D-008, developed ambiguity resolution with three options and recommendation C; a user decision is pending.
- 2026-10-28: Checked vendor/library primary sources and synthetic offset calculations; implemented or executed no calendar functionality.
- 2026-10-28: Status changed from proposed to accepted.
- 2026-10-28: The user agrees with recommendation C: earlier, later, both UTC candidates, or error explicitly selectable per calendar rule, without an implicit default. Window pairing follows separately.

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

- [GraphClockFold](../../src/Doka.Graph/Recurrences/GraphClockFold.cs),
  [CalendarClockResolver](../../src/Doka.Graph/Recurrences/CalendarClockResolver.cs),
  [CalendarClockCandidates](../../src/Doka.Graph/Recurrences/CalendarClockCandidates.cs)
  implement the fold strategies and the candidates of an ambiguous local time.
- [CalendarClockFoldTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarClockFoldTests.cs) check it against the cases above.

### Sources

- [.NET 10 TimeZoneInfo.GetAmbiguousTimeOffsets, including undefined offset order](https://learn.microsoft.com/en-us/dotnet/api/system.timezoneinfo.getambiguoustimeoffsets?view=net-10.0) (primary source; retrieved 2026-10-28).
- [Noda Time 3.2 DateTimeZone.MapLocal](https://nodatime.org/3.2.x/api/NodaTime.DateTimeZone.html#NodaTime_DateTimeZone_MapLocal_NodaTime_LocalDateTime_) (primary source; retrieved 2026-10-28).
- [Noda Time 3.2 Resolvers](https://nodatime.org/3.2.x/api/NodaTime.TimeZones.Resolvers.html) (primary source; retrieved 2026-10-28).
- [RFC 5545 section 3.3.5, DATE-TIME](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.5) (primary source; retrieved 2026-10-28).
