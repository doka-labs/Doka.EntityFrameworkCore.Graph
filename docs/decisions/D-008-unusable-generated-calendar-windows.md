---
id: D-008
status: implemented
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Treatment of empty or reversed window candidates produced by calendar resolution"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-008 -- Choose omission or failure for unusable generated calendar windows

## Context and Problem Statement

The accepted calendar contracts distinguish explicit
[gap strategies](D-006-calendar-nonexistent-local-times.md) and
[local boundary pairs versus start plus duration](D-007-calendar-window-boundary-composition.md).
Even after successful resolution, a boundary pair generated from a
permitted calendar definition can be empty or reversed.

For a local gap [02:00,03:00), the first-valid-instant strategy turns
[02:10,02:40) into the empty boundary pair [03:00,03:00). Shifting by
one hour turns [02:30,03:15) into the reversed pair [03:30,03:15).
Neither produces a positive availability window.

Explicitly assigned invalid input intervals are already rejected under
their accepted write contract. The question here concerns only candidates
from calendar resolution of an otherwise qualified rule. Explicitly
assigning invalid validity and omitting a calendar occurrence through
evaluation are different operations.

Mathematical classification does not automatically determine whether an
unusable occurrence is omitted or its evaluation reports an error. Both
behaviors have domain consumers.

## Decision Drivers

- Invent no positive availability from an empty or reversed candidate.
- Keep rule resolution, input validation, and general errors separate.
- Explicitly distinguish domain-intended omission from mandatory error handling.
- Preserve existing UTC, precision, edge identity, and mutation contracts.
- Define the shared postcondition for calendar windows in one responsible place.
- Introduce neither global error suppression nor mandatory checking of all rules for ordinary graph queries.

## Considered Options

- A: Always omit unusable generated occurrences
- B: Always fail the affected calendar evaluation
- C: Explicitly choose omission or failure per calendar rule

## Decision Outcome

Chosen option: "C: Explicitly choose omission or failure per calendar rule", because
intentional absence of availability and a calendar deviation that must
be reported have different domain requirements. A shared postcondition
can represent both consistently without weakening already accepted input
errors.

The user accepted C. Omission or error is selected explicitly per
calendar rule, without an implicit default. The same selection applies
to both causes described here; empty and reversed remain distinguishable
reasons. No two independent special controls or general Graph error
policy are introduced.

### Consequences

- Good, because applications can distinguish intended omission from erroneous calendar evaluation.
- Good, because only the postcondition of generated candidates consumes this selection; an invalid write request remains an error.
- Good, because the selected semantics can apply jointly to point-in-time queries, journeys, and qualified derivations.
- Bad, because a calendar rule must name another domain-specific selection.
- Bad, because omission removes an expected occurrence, whereas an error can fail an affected evaluation; the application must know its intention.

### Confirmation

The documentation review checks acceptance of D-007 and this record, sources,
and the distinction from stored input intervals. The following cases apply to
the Graph implementation. Each row or parameter assignment is a separate test
with one AAA sequence.

On the day considered, the synthetic test zone changes at 01:00 UTC
from +01:00 to +02:00; the local interval [02:00,03:00) is missing.
All time values refer to the same day. Selection and time values are
fixtures, rather than defaults or real machine time zone requirements.

| Case | Arrange | Act | Assert |
| --- | --- | --- | --- |
| GW-001 | Local boundary form [02:10,02:40), first valid instant; omission for unusable windows. | Resolve the affected occurrence candidate. | UTC [01:00,01:00) is recognized as empty; no occurrence window, no positive substitute duration. |
| GW-002 | As GW-001, but error selected. | Resolve candidates. | Distinguishable calendar error for an empty generated window; disguise it as neither ordinary NoRoute nor successful calendar completion. |
| GW-003 | Local boundary form [02:30,03:15), shifting by the gap duration; omission. | Resolve candidates. | UTC start 01:30 after end 01:15; this candidate is omitted, no swapping into a 15-minute window. |
| GW-004 | As GW-003, but error selected. | Resolve candidates. | Distinguishable calendar error for a reversed generated window; reason distinguishable from emptiness. |
| GW-005 | Boundary form [02:30,03:15), first valid instant; each policy as a separate parameter case. | Resolve candidates. | Valid UTC window [01:00,01:15); the selected policy does not apply to a merely shortened positive window. |
| GW-006 | Start 02:30 plus explicit 45 minutes, shifting; each policy separately. | Resolve candidates. | UTC [01:30,02:15); no artificial derivation of a local end 03:15 from the boundary form. |
| GW-007 | Three separate daily candidates before, on, and after the synthetic jump; unusable only on the transition day; omission. | Evaluate the fully specified finite three-day range. | Both other valid occurrences remain included unchanged. The rule and structural edge remain. No occurrence counting rule decided. |
| GW-008 | Calendar source already produces an error under D-006 during required resolution; omission selected here. | Evaluate the affected candidate. | Original resolution error remains an error; no general catch-and-skip handling. |
| GW-009 | Explicitly assigned UTC input interval with start equal to end or start after end; each a separate test; calendar omission policy present. | Execute the explicit interval write request. | Existing distinguishable input error and no partial mutation; calendar policy is not consumed for this. |
| GW-010 | Incomplete rule, unknown time zone, or nonpositive fixed availability duration; each a separate case. | Qualify the relevant definition or evaluation. | Appropriate configuration/support/value error; no reinterpretation as an omitted occurrence. |
| GW-011 | Required Strict precision error or value-range overflow; each a separate qualified case; omission selected. | Prepare or calculate the affected value. | Existing error contract remains visible; no omission as a hidden loss contract. |
| GW-012 | Finite portion resolved so far contains no usable windows; further necessary coverage is still unproven, then the effective search budget is exhausted. | Execute the exact temporal request. | Search limit or missing completeness proof remains visible; derive neither NoRoute nor optimality from a skipped prefix. |
| GW-013 | Structural request only, even if the same edge has calendar data. | Query the structural view. | No window generation or policy checking; edge presence remains independent of an individual omitted occurrence. |

The examples check the accepted meaning. Error identity, scope
information, necessary cleanup, and honest stream completion retain
their existing contracts. No calendar class, new public error class,
or database function is implemented here.

## Pros and Cons of the Options

### A: Always omit unusable generated occurrences

- Good, because evaluation of other valid occurrences can continue.
- Good, because no artificial availability is produced and the rule is not abandoned because of this candidate.
- Bad, because a domain-expected occurrence can be missing without this category necessarily ending evaluation with an error.
- Bad, because applications with stricter domain requirements cannot select a corresponding error strategy.

### B: Always fail the affected calendar evaluation

- Good, because every unusable occurrence covered here necessarily becomes visible as an error in the required evaluation.
- Good, because incorrectly expected availability is not silently treated as an existing window.
- Bad, because the affected calendar evaluation can fail on a transition day even though other valid occurrences exist.
- Bad, because an application cannot directly express deliberate omission.

### C: Explicitly choose omission or failure per calendar rule

- Good, because both concrete domain requirements are preserved under the same central postcondition.
- Good, because an application need not select global error tolerance for the entire library.
- Bad, because the calendar rule needs an additional explicit behavior specification.
- Bad, because the boundary between an omitted candidate and a real resolution/data error must be observed precisely.

## More Information

#### 1. Shared classification and bounded effect

After the required calendar/time zone resolutions, the complete UTC
boundaries are compared. Start equal to end is empty; start after end
is reversed; start before end is a positive window. Ordering by local
clock time alone cannot replace this proof because of day relationships
and clock transitions.

Only the first two results of an otherwise permitted calendar resolution
consume the selection offered here. Under omission, this candidate
produces no usable window. This is neither stored empty validity nor
structural edge deletion. Other occurrences and the rule identity remain.
Under error, the affected required calendar evaluation ends with a
recognizable domain reason. Such an error must not be reinterpreted as
NoRoute, an empty page, or complete enumeration.

The selection requires neither advance expansion of an unbounded rule
nor checking of all calendar sources during every graph operation. It
applies within the required evaluation and its declared coverage/budget
limits. A successfully evaluated prefix proves no completeness for the
rest of the calendar source.

#### 2. Unchanged input and error contracts

Explicit invalid input intervals, invalid definitions, missing required
data, prohibited durations, unknown zones, support limits, overflows,
and required precision errors do not become occurrence omissions. The
selection is no general exception filter and changes no UTC converter
or Strict contract. This record determines no new precision loss for
calendar evaluation or later materialization.

There is no automatic swapping, minimum extension, shifting to the next
day, or reinterpretation of a boundary form as the fixed-duration form.
The assigned shared calendar foundation owns the postcondition;
providers, point-in-time queries, and journeys use the same meaning
rather than inventing their own skip rules.

#### 3. Distinction from the gap strategy and subsequent topics

D-006 handles an individual nonexistent local specification. D-008
handles the shared postcondition of resolved boundaries. Even explicitly
permitted shifting or clamping can produce an unusable pair. The error
strategy from D-006 therefore does not make this contract redundant.

How skipped candidates count toward an occurrence count remains a
separate subsequent question. Pairing repeated local times is likewise
not decided by handling unusable results. No new default year is
introduced as a planning horizon.

#### 4. Primary sources and our product decision

RFC5545 is read with verified erratum 4271. It separates invalid dates,
which are skipped, from nonexistent local times, whose resolution is
described in section 3.3.5. This establishes no requirement to skip
reversed Graph calendar windows.

Noda Time permits equal boundaries as an empty Interval object and
rejects reversed constructor boundaries. This object contract supports
the distinction but does not determine the error boundary of our calendar
evaluation. C is Graph's own accepted decision. Neither native iCalendar
compatibility nor a new Noda Time dependency is promised.

### Re-evaluation Triggers

- A concrete calendar consumer needs different domain handling of the two causes.
- A new window form produces additional result categories that do not match the existing classification.
- A new native materialization or provider qualification cannot preserve the shared postcondition.
- Explicitly changed calendar or interval semantics change the distinction from the write contract.

### Decision History

- 2026-10-28: Decision recorded with status proposed.
- 2026-10-28: After acceptance of both window forms, developed options for empty and reversed generated candidates; recommendation C is not yet accepted.
- 2026-10-28: Checked primary sources including Verified Errata 4271 and synthetic calculations; implemented or executed no calendar functionality.
- 2026-10-28: Status changed from proposed to accepted.
- 2026-10-28: The user accepted C: omission or error explicitly selectable per calendar rule, without an implicit default. Existing input and error contracts remain intact.

- 2026-10-29: Added the record to the standalone repository corpus; preserved sources and contract/case identifiers. Inclusion grants no new acceptance or implementation confirmation.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-29: Confirmed by the family proofs F01 through F30 of the coverage
  ledger and the Release runs of this date with SDK 10.0.404 and runtime
  10.0.15: all ten test projects in default selection, every explicit lane
  including packaging and benchmark smoke, the native suite on MariaDB 10.11,
  11.4, 11.8 and 12.3 and MySQL 8.4 and 9.7, and all six portable targets, each
  with no failures. SQL Server native execution is not claimed.
- 2026-11-29: Status changed from accepted to implemented.
- 2026-12-15: Linked the implementation and its tests; the decision is unchanged.

### Implementation References

- [GraphGeneratedWindowPolicy](../../src/Doka.Graph/Recurrences/GraphGeneratedWindowPolicy.cs),
  [CalendarWindowComposer](../../src/Doka.Graph/Recurrences/CalendarWindowComposer.cs)
  implement the policy for empty and reversed generated windows.
- [CalendarGeneratedWindowTests](../../tests/Doka.Graph.Tests/Recurrences/CalendarGeneratedWindowTests.cs) check it against the cases above.

### Sources

- [RFC 5545 section 3.3.10, recurrence rules](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.3.10) (primary source; retrieved 2026-10-28).
- [RFC 5545 verified technical erratum 4271](https://errata.rfc-editor.org/eid4271/) (primary source; retrieved 2026-10-28).
- [Noda Time 3.2 Interval](https://nodatime.org/3.2.x/api/NodaTime.Interval.html) (primary source; retrieved 2026-10-28).
