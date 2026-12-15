---
id: D-010
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Explicit pairing of ambiguous local start and end candidates for calendar windows"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-010 -- Pair ambiguous calendar boundaries through an explicit window policy

## Context and Problem Statement

The accepted [fold contract](D-009-calendar-ambiguous-local-times.md)
preserves both UTC candidates of an ambiguous local time when requested.
For the [local start/end form](D-007-calendar-window-boundary-composition.md),
this does not yet determine which starts and ends belong together.

For the synthetic backward transition from 03:00 to 02:00, the local
boundaries [02:15,02:45) have the following UTC candidates:

- Start: 00:15 and 01:15 UTC.
- End: 00:45 and 01:45 UTC.

Two corresponding 30-minute windows and one continuous 90-minute window
describe different availability. In the first case, [00:45,01:15) UTC
remains inactive; in the second, availability is preserved from the first
start to the last end. The second contract suits deliberately continuous
availability, the first the corresponding two executions of the boundary
pair.

The choice is a new calendar behavior decision. Vendor sources
substantiate the UTC candidates but prescribe neither Graph window
pairing.

## Decision Drivers

- Preserve both valid UTC mappings following the accepted fold selection.
- Distinguish continuous outer bounds and corresponding boundary pairs in domain terms.
- Generate no artificial Cartesian pairs and errors.
- Preserve existing individual validation, the D-008 omission/error selection, and window union.
- Maintain pairing in one responsible calendar foundation.
- Introduce no different meaning for the fixed elapsed duration form or ordinary graph operations.

## Considered Options

- A: Form one continuous outer window
- B: Pair corresponding UTC candidates
- C: Explicitly select outer or corresponding pairing per calendar rule

## Decision Outcome

Chosen option: "C: Explicitly select outer or corresponding pairing per calendar rule", because
a deliberately continuous period and corresponding windows have two
meaningful availability intentions. Explicit selection prevents Graph
from silently prescribing either as the general meaning of both.

The user accepted C. For a local boundary form with the both fold
strategy, the pairing mode is explicitly specified in the calendar rule,
without an implicit default. A different fold strategy or the
start-plus-duration form creates no additional required pairing selection.
An unknown selection does not become the supposedly safer variant.

### Consequences

- Good, because the two availabilities with different domain meanings remain explicitly representable.
- Good, because the same candidate resolver and downstream UTC window foundation are consumed.
- Good, because local end time and elapsed duration retain their already accepted meanings.
- Bad, because authors of applicable calendar rules must make another domain-specific selection.
- Bad, because corresponding pairing must not be confused with a general membership test of local clock times.

### Confirmation

Documentation checks cover acceptance of D-009 and this record, sources, and
exact examples. The following acceptance tests apply to the Graph
implementation. Each table row or parameter assignment is a separate test with
exactly one Arrange/Act/Assert sequence.

The synthetic zone changes at 01:00 UTC from +02:00 to +01:00.
Locally, [02:00,03:00) occurs twice. Clock times refer to the same test
day, except where a previous day is explicitly named.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| CP-001 | Local boundary form [02:15,02:45), fold both, outer window. | Compose selected candidates into windows. | Exactly UTC [00:15,01:45), 90 minutes, explicitly continuous. |
| CP-002 | Same local boundary pair, fold both, corresponding. | Compose candidates and union valid windows. | UTC [00:15,00:45) and [01:15,01:45), 60 minutes total; [00:45,01:15) remains inactive. |
| CP-003 | Local boundary pair [01:45,02:30), fold both, corresponding; start unambiguous. | Compose candidates and union. | Before union [previous day 23:45,00:30) and [previous day 23:45,01:30); afterward one 105-minute window ending at 01:30. |
| CP-004 | Local boundary pair [02:30,03:15), fold both, corresponding; end unambiguous. | Compose candidates and union. | Before union [00:30,02:15) and [01:30,02:15); afterward [00:30,02:15), 105 minutes. |
| CP-005 | Local boundary pair [01:30,03:30), both boundaries unambiguous; each selected mode as a separate case. | Compose windows. | UTC [previous day 23:30,02:30), three hours; only one candidate pair. |
| CP-006 | Different synthetic zone: change at 01:00 UTC from +02:00 to +01:30; local pair [02:35,02:45), fold both; modes separately. | Form windows. | Corresponding [00:35,00:45) and [01:05,01:15); outer window [00:35,01:15), 40 minutes. No one-hour constant. |
| CP-007 | Start-plus-duration form: local start 02:15, fold both, explicit 20 minutes. | Evaluate both start candidates with UTC duration addition. | Windows [00:15,00:35) and [01:15,01:35); no local end candidate set and no pairing mode consumed. |
| CP-008 | As CP-002, but D-008 error selected. | Evaluate corresponding pairing. | Both valid 30-minute windows; the unselected cross pair (01:15,00:45) is never generated and triggers no error. |
| CP-009 | Local boundary definition without a required end specification; outer mode selected. | Qualify the definition. | Definition error before pairing; no outer window legitimizes missing required data. |
| CP-010 | Different synthetic zone with forward gap [02:00,03:00); local boundaries [02:10,02:40), first valid instant, both resolve to 01:00 UTC; D-008 policies separately. | Check the sole selected pairing candidate produced. | Empty candidate; omission or error according to D-008. No minimum extension through a pairing mode. |
| CP-011 | Forward gap as CP-010, local boundaries [02:30,03:15), shifting by the gap duration; D-008 policies separately. | Check the sole pairing candidate. | UTC 01:30 after 01:15, reversed; D-008 determines the consequence, no automatic switch to the other pairing or duration form. |
| CP-012 | Candidates from CP-002 are passed in arbitrary array order. | Form corresponding UTC pairing. | CP-002 result independent of input order. |
| CP-013 | Structural request without calendar evaluation. | Execute the request. | No fold pairing or additional time window work consumed. |

Expectations are derived from explicit offset calculations and independent
set membership checks. They are neither native DB/EF execution nor
performance qualification.

## Pros and Cons of the Options

### A: Form one continuous outer window

- Good, because availability is preserved continuously from the earliest selected start to the latest selected end.
- Good, because this intention is described directly by the outer boundary candidates.
- Bad, because the example also makes the time between the two corresponding windows available.
- Bad, because an application cannot select two corresponding windows as such.

### B: Pair corresponding UTC candidates

- Good, because the earlier start belongs to the earlier end and the later start to the later end.
- Good, because no additional cross combinations between these pairs are produced.
- Bad, because deliberate continuous availability between separate windows cannot be selected directly.
- Bad, because the result can be nested when only one boundary is ambiguous and need not remain two separate windows after union.

### C: Explicitly select outer or corresponding pairing per calendar rule

- Good, because both concrete domain availability intentions are preserved under one shared execution contract.
- Good, because no second calendar core or general pairing plugin is required.
- Bad, because an applicable rule must explicitly declare its pairing intention.
- Bad, because selection, postcondition, and union must remain clearly separated so that no mode becomes an error repair mechanism.

## More Information

#### 1. Shared sequence and unambiguous pairing definition

The definition is first qualified with all required data. Required local
values are then resolved under D-006/D-009. Pairing neither restores an
already skipped candidate nor suppresses a resolution error.

The selected UTC start candidates S and end candidates E are each
considered distinctly in UTC order. Under the accepted mapping contract,
there are one or two valid candidates per required local boundary;
a skipped boundary produces no pair.

| Mode | Exact selected pairing |
| --- | --- |
| Outer window | One pair of the earliest S and latest E. |
| Corresponding, both sides have two candidates | Earliest S with earliest E and latest S with latest E. |
| Corresponding, one side unambiguous | Pair the one candidate on this side with each ordered candidate on the other side. |
| Both sides unambiguous | Exactly the one pair. |

The selected pairs are then individually checked under D-008 for
nonemptiness and order. Under omission, only the affected selected
window candidate is omitted. Under error, the affected calendar
evaluation remains erroneous. Only afterward are valid windows of the
same edge unioned according to the existing contract. Union must not
repair an invalid pair.

Unselected cross combinations are not generated erroneous occurrences.
In particular, corresponding mode need not first build a Cartesian
product and submit its artificial backward pair to the D-008 error
strategy. With the current one/two-candidate forms, A needs one selected
pair and B at most two; this is a semantic set size, rather than a
measured RAM commitment.

#### 2. Limits of the corresponding meaning

Corresponding describes endpoint pairing. It promises no general
pointwise membership of all intermediate local clock times in a local
interval. For the local pair [01:45,02:30), the start is unambiguous but
the end has two candidates. Pairing produces two nested windows whose
union extends from the unambiguous start to the later end.

This property is explicit and is no hidden third form. Splitting at
every time zone transition with newly introduced boundaries would be
a different local set contract; it is not presented here as an
equivalent implementation of endpoint pairing.

The outer form is likewise an explicitly selected intention. It is
neither activated as a fallback after failed corresponding pairing nor
derived from an invalid definition. It introduces neither automatic
day shifting nor fixed duration.

#### 3. Other forms, identities, and open subsequent contracts

With earlier or later from D-009, each required ambiguous boundary has
exactly the one selected candidate. With error, ambiguity prevents
pairing entirely. The fixed elapsed duration form from D-007 continues
to calculate an end on the UTC timeline for each selected start; this
pairing mode does not concern it.

Windows remain availability of the same logical edge and graph context.
Overlapping or directly adjacent valid windows are unioned; this does
not close a real gap in the selected time set. Provenance, rule identity,
and counting unit must not be derived from the number of unioned segments.

Occurrence counting, bounds, exceptions, and missing calendar days retain
their separate decisions. No ordinary graph query needs new pairing
configuration.

#### 4. Sources and our product decision

Microsoft describes valid UTC offset candidates and their undefined
array order. Noda Time documents complete local mapping information
with zero, one, or two matches. These vendor sources support candidate
generation.

They prescribe neither outer windows nor corresponding pairing. The
window semantics compared here and recommendation C are Graph's own
accepted decisions. No new package dependency or RFC pairing
compatibility is promised.

### Re-evaluation Triggers

- A concrete calendar consumer needs another domain-justified window pairing.
- A new qualified time zone source supplies candidate forms outside the one/two-candidate contract.
- New source contributions, exceptions, or counting definitions cannot be related unambiguously to the selected windows.
- A provider/mapping route cannot preserve the selected pairing and union contract.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: After acceptance of D-009, developed window pairing with three options and recommendation C; a user decision is pending.
- 2026-10-28: Checked vendor sources and synthetic UTC/union calculations; implemented or executed no calendar functionality.
- 2026-10-28: Status changed from proposed to accepted.
- 2026-10-28: The user agrees with recommendation C: outer window or corresponding pairing explicitly selectable for the applicable calendar rule, without an implicit default.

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

- [GraphBoundaryPairing](../../src/Doka.Graph/Recurrences/GraphBoundaryPairing.cs),
  [CalendarWindowComposer](../../src/Doka.Graph/Recurrences/CalendarWindowComposer.cs)
  implement the boundary pairing.
- [CalendarWindowCompositionTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarWindowCompositionTests.cs) and
  [CalendarGeneratedWindowTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarGeneratedWindowTests.cs) check it against the cases above.

### Sources

- [.NET 10 TimeZoneInfo.GetAmbiguousTimeOffsets, including undefined offset order](https://learn.microsoft.com/en-us/dotnet/api/system.timezoneinfo.getambiguoustimeoffsets?view=net-10.0) (primary source; retrieved 2026-10-28).
- [Noda Time 3.2 DateTimeZone.MapLocal](https://nodatime.org/3.2.x/api/NodaTime.DateTimeZone.html#NodaTime_DateTimeZone_MapLocal_NodaTime_LocalDateTime_) (primary source; retrieved 2026-10-28).
