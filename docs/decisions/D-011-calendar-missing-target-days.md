---
id: D-011
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Explicit handling of absent target days in monthly and yearly calendar recurrences"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-011 -- Handle absent calendar target days explicitly

## Context and Problem Statement

A permitted monthly pattern on the 31st has no exact matching day in
February. A yearly recurrence on February 29 has no exact matching day
in a non-leap year. The pattern describes its calendar intention; it is
not an invalid DateTime value that users are expected to construct first.

The [window forms](D-007-calendar-window-boundary-composition.md),
[gap strategies](D-006-calendar-nonexistent-local-times.md),
[fold strategies](D-009-calendar-ambiguous-local-times.md),
[window pairing](D-010-calendar-ambiguous-boundary-pairing.md), and
[handling of generated unusable windows](D-008-unusable-generated-calendar-windows.md)
are already accepted. Selection of a nonexistent calendar day precedes
local clock-time/window resolution and is not automatically determined
by these decisions.

This topic concerns only applicable monthly and yearly calendar rules.
It introduces no new public date types, business-day calendars, or
holiday services.

## Decision Drivers

- Distinguish exact day patterns and month-end substitution in domain terms.
- Handle missing occurrences or mandatory errors explicitly.
- Preserve the pattern and anchor despite individual substitutions.
- Centrally separate date generation from time zone resolution and window composition.
- Avoid mixing invalid parameters and ordinary UTC inputs with this special case.
- Create no new required selections for timeless graphs, UTC periods, or other calendar families.

## Considered Options

- A: Always omit occurrences with an absent target day
- B: Always use the last valid day of the target month
- C: Explicitly choose omission, last valid day, or failure per calendar rule

## Decision Outcome

Chosen option: "C: Explicitly choose omission, last valid day, or failure per calendar rule", because
an exact pattern day, month-end substitution, and mandatory error handling
express different domain intentions. A fixed global policy would exclude
applicable requirements in each case.

The user accepted C. Omission, last valid day, or error is selected
explicitly for a monthly or yearly calendar rule, without an implicit
default.

### Consequences

- Good, because exact day patterns and month-end substitution remain expressible under the same calendar foundation.
- Good, because substitutions do not permanently change the original pattern phase.
- Good, because ordinary DateTime/UTC request values need no additional preparation.
- Bad, because authors of applicable calendar rules must determine their domain-specific treatment of missing days.
- Bad, because omission removes an occurrence, substitution changes its date, and error can fail the required evaluation.

### Confirmation

Documentation checks cover the accepted status of D-010 and this record,
sources, and examples. The following acceptance tests apply to the Graph
implementation. Each table row or parameter assignment is a separate test with
one Arrange/Act/Assert sequence.

Fixtures use the Gregorian calendar and an explicit UTC calendar time
zone with an unambiguous positive time window from 09:00 to 10:00.
Expectations therefore test day selection without additional gap/fold
cases. The date notation is no new public DateOnly API.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| MD-001 | Monthly on the 31st; target month February 2026; omission. | Evaluate the required date candidate. | No occurrence for this target month, no edge or rule removal. |
| MD-002 | Same target month and pattern day; last valid day. | Evaluate candidates. | Date 2026-02-28; the time window is then formed according to the existing rules. |
| MD-003 | Same target month and pattern day; error. | Evaluate the required candidate. | Distinguishable error for the missing target-day value; no implicit substitute and no ordinary NoRoute. |
| MD-004 | Monthly on the 31st, last valid day, target months January through April 2026. | Evaluate exactly this finite range. | Date sequence 2026-01-31, 2026-02-28, 2026-03-31, 2026-04-30; no drift to the 28th of subsequent months. |
| MD-005 | Monthly on the 31st, last valid day; target month February 2024. | Evaluate candidates. | Date 2024-02-29; leap year accounted for. |
| MD-006 | Monthly on the 15th; February 2026; each strategy separately. | Evaluate candidates. | 2026-02-15 for all strategies. Last valid day substitutes only for a missing pattern day. |
| MD-007 | Yearly on February 29; target year 2025; strategies as separate parameter cases. | Evaluate candidates. | Omission: no occurrence; last valid day: 2025-02-28; error: distinguishable rejection of the required candidate. |
| MD-008 | Yearly on February 29, last valid day; target years 2024, 2025, and 2028. | Evaluate exactly these target years. | 2024-02-29, 2025-02-28, and 2028-02-29; substitution does not permanently change the pattern day. |
| MD-009 | Monthly on the 31st, omission; January through March 2026 without further bounds or exceptions. | Evaluate the finite range. | January and March remain on the 31st; missing February does not shift the pattern phase. No Count semantics anticipated. |
| MD-010 | Day number 0 or 32, month number 0 or 13, or nonpositive pattern interval; each a separate case. | Qualify the relevant rule definition. | Appropriate parameter/definition error regardless of missing-day selection; no general catch-and-skip. |
| MD-011 | Structural request without calendar evaluation. | Execute the request. | No day substitution, calendar generation, or new configuration requirement. |

Expected dates can be checked independently using the lengths of the
explicitly named Gregorian months. This does not replace production
rule validation, provider translation, or evaluation of the accepted
clock-time/window contracts.

## Pros and Cons of the Options

### A: Always omit occurrences with an absent target day

- Good, because no other day replaces the exact pattern day.
- Good, because this aligns on this point with RFC handling of invalid generated dates.
- Bad, because no corresponding occurrence is produced in the target month or target year.
- Bad, because applications can select neither month-end substitution nor mandatory error handling.

### B: Always use the last valid day of the target month

- Good, because a missing pattern day can be substituted within the same target month.
- Good, because, for example, the 31st falls on the last valid date in short months.
- Bad, because the occurrence does not take place on the originally requested day.
- Bad, because applications cannot express an exact pattern day without substitution or a mandatory error.

### C: Explicitly choose omission, last valid day, or failure per calendar rule

- Good, because the three concrete calendar intentions are preserved with shared day evaluation.
- Good, because the optional strategy is consumed only for applicable calendar families.
- Bad, because an applicable rule must name the selection explicitly.
- Bad, because applications must not treat a missing occurrence, substitute date, and error as the same meaning.

## More Information

#### 1. Accepted effect and unchanged anchor

| Strategy | Monthly on the 31st, February 2026 | Yearly on February 29, target year 2025 |
| --- | --- | --- |
| Omission | No occurrence for this target month. | No occurrence for this target year. |
| Last valid day of the target month | 2026-02-28. | 2025-02-28. |
| Error | Error for the required missing candidate. | Error for the required missing candidate. |

When the pattern day exists, all strategies use that day. The pattern
phase still comes from the original definition and its declared anchor.
A substitute date is not passed on as a new pattern day. A skipped
candidate likewise shifts neither the month/year step nor the anchor.

Only the determined date is then evaluated with the required local
time value and accepted gap/fold/window rules. Month-end substitution
therefore does not yet guarantee a usable window under all subsequent
rules. One shared calendar foundation owns these steps; no second
evaluation engine is introduced.

#### 2. Limits and unchanged errors

Missing target days are handled within permitted pattern parameters.
This is no general mode for invalid dates, missing required fields,
unknown time zones, or overflows. The relevant errors remain visible.
Ordinary UTC writes and DateTime request values retain their already
accepted contract.

The error strategy requires no advance expansion of an unbounded rule.
However, a required erroneous candidate must not be presented as
ordinarily skipped or as proven unreachability. Value ranges and honest
temporal coverage remain independent.

This choice does not yet determine whether skipped or substituted
candidates consume an occurrence count or how a UTC rule end bound
applies. These two already named subsequent topics remain open.

#### 3. Sources and our product decision

RFC5545 section 3.3.10 with Verified Errata 4271 handles invalid generated
dates by skipping and not counting them. Its day handling substantiates
one alternative; its counting definition is not adopted here as a Graph
decision. Nonexistent local times remain separate from missing calendar
days.

For DateTime.AddMonths, Microsoft documents use of the last valid day
when the day is missing in the target month. This substantiates the
other conversion contract; it does not mean Graph is defined by repeated
addition to an already corrected date.

C and explicit selection per applicable Graph rule are our own accepted
product decisions. Neither an RFC parser nor a new library dependency
is introduced.

### Re-evaluation Triggers

- A concrete calendar consumer needs another domain-justified day substitution.
- A new qualified calendar family needs different permitted pattern parameters.
- The counting definition or rule bound reveals a contradiction with candidate generation.
- A provider/mapping route cannot preserve the declared day and anchor semantics.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: After acceptance of D-010, developed the missing-day question with three options and recommendation C; a user decision is pending.
- 2026-10-28: Specifically inventoried the remaining calendar coordination as missing days, occurrence counting, and rule end; separated technical consequences.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: The user agrees with recommendation C: omission, last valid day, or error explicitly selectable per applicable calendar rule, without an implicit default.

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

- [GraphMissingDay](../../src/Doka.Graph/Recurrences/GraphMissingDay.cs),
  [GraphCalendarPattern](../../src/Doka.Graph/Recurrences/GraphCalendarPattern.cs),
  [CalendarPatternCursor](../../src/Doka.Graph/Recurrences/CalendarPatternCursor.cs)
  implement the treatment of a missing target day.
- [CalendarPatternTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarPatternTests.cs) check it against the cases above.

### Sources

- [RFC 5545 section 3.3.10, recurrence rules](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.10) (primary source; retrieved 2026-10-28).
- [RFC 5545 verified technical erratum 4271](https://www.rfc-editor.org/errata/rfc5545) (primary source; retrieved 2026-10-28). The authoritative entry is 4271, marked Verified.
- [.NET 10 DateTime.AddMonths](https://learn.microsoft.com/en-us/dotnet/api/system.datetime.addmonths?view=net-10.0) (primary source; retrieved 2026-10-28).
