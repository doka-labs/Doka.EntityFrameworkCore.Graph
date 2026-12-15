---
id: D-006
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Selectable treatment of nonexistent local times in calendar recurrence rules"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-006 -- Resolve nonexistent local recurrence times explicitly

## Context and Problem Statement

Calendar recurrences map a local calendar intention in an explicitly
assigned time zone to UTC. If the local clock jumps from 02:00 to 03:00,
02:30 does not exist on that day. A rule with that local value needs
declared handling.

The accepted native rule language is typed and structured.
It promises no general RFC5545 text compatibility. Fixed UTC periods
remain separate from calendar rules. The gap resolution considered here
is needed only by the corresponding calendar sources. Ordinary structural
queries need no calendar resolver.

The public primary sources show several well-supported contracts.
RFC5545 is evaluated together with verified erratum 4271: invalid dates
and nonexistent local times have different rules. Java documents shifting
by the gap duration; Noda Time distinguishes that shift, the first valid
instant afterward, and an error strategy. This supports the alternatives,
without requiring adoption of a single default.

This first calendar topic covers the available strategies and their
selection. Building a complete availability window from two boundaries
is a subsequent question that must be resolved explicitly.

## Decision Drivers

- Preserve the domain's calendar intention and specify each substitution visibly.
- Represent rule-dependent requirements explicitly rather than through machine defaults.
- Maintain shared time zone resolution centrally and separate it from graph traversal.
- Keep UTC periods and ordinary graph operations lightweight.
- Make the distinction between shifting and clamping at the gap's end visible.
- Distinguish errors from ordinary absence of availability.
- Introduce no new library dependency or general resolver plugin architecture.

## Considered Options

- A: Generated occurrences always skip gaps
- B: Gap times always shift by the actual gap duration
- C: Each calendar rule explicitly selects its gap strategy

## Decision Outcome

Chosen option: "C: Each calendar rule explicitly selects its gap strategy", because
skipping, shifting, the first valid instant, and an error express different
domain intentions. A fixed global policy would hide these differences or
exclude suitable calendar rules.

The user accepted C: all four strategies are explicitly selectable per
calendar rule. No implicit default is set. The selection belongs to the
explicit optional calendar rule, rather than to each graph call or each
examined edge.

### Consequences

- Good, because suitable calendar intentions remain expressible under the same shared resolution contract.
- Good, because the ordinary graph core and UTC periods need no additional configuration.
- Good, because shifting by the gap duration is not confused with the first valid instant.
- Bad, because users must determine a calendar rule's domain-specific gap strategy when creating it.
- Bad, because selection and window composition must be documented together unambiguously; resolving one boundary alone does not prove a valid window.

### Confirmation

The documentation review checks the MADR profile, sources, exact examples,
selection status, and unchanged existing decisions.

Separate tests, each with one Arrange/Act/Assert sequence, cover the
implementation:

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GAP-001 | Synthetic time zone rule with a 02:00 -> 03:00 jump; local occurrence time 02:30, skipping selected. | Resolve the affected occurrence candidate. | This candidate produces no occurrence; no hidden substitute time and no structural edge deletion. |
| GAP-002 | Same jump and local time; shifting by the gap duration selected. | Resolve the local candidate. | Substitute time 03:30 under the subsequent time zone rule; no hard-coded assignment to 03:00. |
| GAP-003 | Same jump and local time; first valid instant selected. | Resolve the local candidate. | First valid instant after the gap, locally 03:00 here; not 03:30. |
| GAP-004 | Same jump and local time; error selected. | Resolve the affected candidate. | Distinguishable calendar error; disguise it as neither skipping nor ordinary NoRoute. |
| GAP-005 | Synthetic 02:00 -> 02:30 jump; candidate 02:10; shifting selected. | Resolve the local candidate. | Substitute time 02:40 based on the actual 30-minute gap duration; no one-hour constant. |
| GAP-006 | Ordinary unambiguous local time outside any gap; a separate parameter assignment for each strategy. | Resolve candidates. | The same UTC instant determined by the declared time zone for every strategy. |
| GAP-007 | Daily local rule at 02:30; exactly one day has the synthetic gap; a later day is unambiguous again. | Generate candidates for the later day. | Local pattern time 02:30 again, no permanent shift of the rule to 03:30. |
| GAP-008 | Structural request without a calendar source. | Execute the request. | No calendar rule, time zone resolution, or gap strategy consumed. |

The fixtures are explicit synthetic rules and make no claim about a
particular current local calendar. They require neither a machine time
zone change nor a real daylight saving time transition during the test
run. Boundary cases for window composition will be added after that
composition is defined.

## Pros and Cons of the Options

### A: Generated occurrences always skip gaps

- Good, because no other instant replaces a nonexistent local pattern time.
- Bad, because no corresponding occurrence is produced on the affected date, even if the application needs later availability.
- Bad, because applications cannot express an explicit stricter error intention or an alternative substitution intention.

### B: Gap times always shift by the actual gap duration

- Good, because the position within the missing clock interval is preserved; with a one-hour gap, 02:30 becomes 03:30.
- Good, because applications receive a later substitute for the affected local occurrence.
- Bad, because the actual local occurrence differs from the specified time, even when the domain requires skipping.
- Bad, because applications can select neither the earliest valid instant nor explicit error handling.
- Bad, because a shifted boundary can form an invalid window with an unchanged other boundary.

### C: Each calendar rule explicitly selects its gap strategy

- Good, because the four behaviors with distinct domain meanings are explicitly selectable.
- Good, because a central calendar foundation can evaluate these strategies consistently for all relevant consumers.
- Good, because selection requires no second calendar engine, arbitrary delegate, or general strategy registry.
- Bad, because a calendar rule must explicitly include its strategy.
- Bad, because applications must not treat different resolutions as equivalent; in particular, they change local distances differently.

## More Information

#### 1. Accepted strategies under C

All values refer to a declared time zone rule with the gap [02:00,03:00).
No particular country, year, or server default is assumed. The examples
explain local resolution of an occurrence candidate or a time value
needed for it.

| Strategy | Example 02:30 | Domain benefit | Domain consequence |
| --- | --- | --- | --- |
| Skip the affected occurrence | No occurrence. | The pattern time is not replaced by another clock time. | No availability is produced for this candidate. |
| Shift by the actual gap duration | 03:30. | Relative position within the missing time interval is preserved. | The local clock time differs from the original pattern. |
| Use the first valid instant afterward | 03:00. | Earliest usable substitution after the gap. | Different missing local times can map to the same instant; local distances are lost. |
| End the affected resolution with an error | Calendar error. | A substitution prohibited by the domain becomes visible. | The affected calendar evaluation can fail; this is no hidden skip strategy. |

The gap duration comes from the declared time zone rule and is not a
one-hour constant. Substitution at a single point does not shift the
anchor of all subsequent local occurrences. Selection and parameters
can be prepared as a qualified rule description; this implies no new
execution or allocation requirement per graph edge. No measured
performance or memory improvement is claimed.

The error strategy concerns an invalid candidate that actually needs
evaluation. It requires no advance expansion of an unbounded rule,
rejection of all calendar sources, or change to the accepted UTC input
conversion.

#### 2. Boundary of this first calendar topic

The interaction of both boundaries of an occurrence window still needs
a separate decision. For [02:30,03:15), shifting only the start to 03:30
can reverse their order. The first valid start, 03:00, would instead
yield a shorter window. A strategy for a single local time value does
not automatically decide this composition. Existing rules for valid
stored intervals are not implicitly revoked.

Further coordination also includes repeated local clock times, missing
calendar days, and bounding/counting and exception contracts. This record
sets neither defaults nor new RFC compatibility there. This record does
not decide how Graph counts skipped candidates toward occurrence limits.

#### 3. Source findings and our derivation

The earlier summary of the unmodified RFC paragraph was incomplete
without the erratum. Verified technical erratum 4271 (confirmed on
February 17, 2015) corrects section 3.3.10: invalid dates are skipped and
not counted; nonexistent local times are handled according to section
3.3.5. That section uses the UTC offset before the gap. The unmodified
RFC also contains a later cross-reference to precisely this resolution.
Therefore no general RFC obligation to skip generated nonexistent local
times is claimed. Graph's explicit selection of all four strategies
remains an independent accepted product decision.

Java documents shifting by the actual gap duration. Noda Time documents
shifting, the first valid instant, and errors separately. .NET documents
detection of nonexistent local times. This evidence supports real
alternatives; our selection per calendar rule is Graph's own accepted
contract. The sources establish no new dependency on Java or Noda Time.

### Re-evaluation Triggers

- A concrete calendar consumer needs another resolution strategy justified by the domain.
- The window composition still to be defined reveals a contradiction with an offered strategy.
- A qualified time zone/provider binding cannot preserve the selected contract.
- A separately commissioned interoperability feature requires precisely defined standard semantics.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: Developed the first calendar topic with three product options and recommendation C; a user decision is pending.
- 2026-10-28: Checked RFC, vendor, and library primary sources; implemented or executed no calendar functionality.
- 2026-10-28: Status changed from proposed to accepted.
- 2026-10-28: The user explicitly accepted C with all four strategies per calendar rule; no implicit default. Window composition remains a separate subsequent topic.
- 2026-10-28: Source correction after reviewing Verified Errata 4271: the earlier claim of an RFC obligation to skip generated nonexistent local times was incomplete. Graph's accepted selection C remains unchanged.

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

- [GraphClockGap](../../src/Doka.Graph/Recurrences/GraphClockGap.cs),
  [CalendarClockResolver](../../src/Doka.Graph/Recurrences/CalendarClockResolver.cs),
  [CalendarClockMap](../../src/Doka.Graph/Recurrences/CalendarClockMap.cs)
  implement the gap strategies and their resolution.
- [CalendarClockGapTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarClockGapTests.cs) check it against the cases above.

### Sources

- [RFC 5545 section 3.3.10, recurrence rules](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.10) (primary source; retrieved 2026-10-28).
- [RFC 5545 section 3.3.5, DATE-TIME](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.5) (primary source; retrieved 2026-10-28).
- [RFC 5545 verified technical erratum 4271](https://errata.rfc-editor.org/eid4271/) (primary source; retrieved 2026-10-28).
- [Java SE 25 ZonedDateTime, gaps and overlaps](https://docs.oracle.com/en/java/javase/25/docs/api/java.base/java/time/ZonedDateTime.html) (primary source; retrieved 2026-10-28).
- [Noda Time 3.2 Resolvers](https://nodatime.org/3.2.x/api/NodaTime.TimeZones.Resolvers.html) (primary source; retrieved 2026-10-28).
- [.NET 10 TimeZoneInfo.IsInvalidTime](https://learn.microsoft.com/en-us/dotnet/api/system.timezoneinfo.isinvalidtime?view=net-10.0) (primary source; retrieved 2026-10-28).
