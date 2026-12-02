---
id: D-018
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "UTC input interpretation, stored precision and canonical half-open availability"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-018 -- Separate UTC interpretation from stored interval normalization

## Context and Problem Statement

Applications commonly supply DateTime.UtcNow and may already configure
a UTC ValueConverter on their EF properties. Those values can carry
finer precision than the declared database fields. Rejecting every
non-microsecond value would interrupt the agreed ordinary write path.
Applying the same precision reduction to journey calculations would
instead change their separately agreed tick arithmetic.

Availability also has distinct input, mathematical and persistence
roles. A user-supplied stored interval must be nonempty, whereas the
intersection or withdrawal of valid windows can produce no available
times. An empty window collection preserves its owning edge's identity
and data. Combining those states into one implicit deletion or sentinel
date would lose the selected behavior.

The UTC, precision, interval and window-operation choices below were
explicitly agreed before implementation. This record consolidates those
choices in the repository. It does not establish native EF/provider
qualification or a measured performance advantage.

## Decision Drivers

- Support ordinary UTC inputs and compatible existing host converters
  without requiring callers to trim timestamps themselves.
- Keep input interpretation, stored precision and calculated request
  instants under separate authoritative rules.
- Preserve inclusive starts, exclusive ends and explicit unbounded
  sides without artificial minimum/maximum date sentinels.
- Distinguish invalid input from a legitimate empty result set.
- Centralize interval validation and algebra for queries, mutations,
  recurrence expansion, duration coverage and maintenance.
- Keep time-related state out of ordinary structural graph operations.

## Considered Options

- Separate UTC input conversion and canonical stored availability
- Require callers to pre-normalize every value and preserve window splits

## Decision Outcome

Chosen option: "Separate UTC input conversion and canonical stored availability", because
it preserves the ordinary application write path and supplies one
interval meaning to the optional temporal consumers.

The default DateTime input interpretation follows ToUniversalTime:
Unspecified is treated as local machine time. An optional pure input
converter belongs to one temporal graph mapping. Already explicit UTC
or offset instants preserve their moment. The input converter does not
run again for calculated UTC arrivals or raw values reconstructed from
an explicitly UTC storage role.

Stored fields follow their declared precision. The MariaDB default is
UTC DATETIME(6), with deterministic downward normalization to complete
microseconds. Rejecting precision loss remains an explicit selection.
Exact-tick request and journey values retain their precision; an AsOf
translation must preserve the exact membership predicate.

### Consequences

- Good, because normal fine UTC inputs remain usable without caller
  precision preparation, while strict consumers can detect loss.
- Good, because interval membership and set operations have one shared
  implementation instead of provider-specific reinterpretations.
- Good, because canonical windows remove redundant overlap without
  inventing availability across positive gaps.
- Bad, because flooring changes stored boundaries and can collapse a
  short valid input; that case requires an explicit error.
- Bad, because canonical availability does not preserve original window
  contribution identity. Host provenance requires its own mapped roles.
- Bad, because EF converters, native ranges and SQL predicates still
  require qualified adapter composition and native tests.

### Confirmation

Required pure-rule checks include:

- Fine UTC values normalize deterministically and idempotently; a
  strict precision policy rejects loss before any persistent effects.
- Unspecified follows the configured interpretation. Explicit UTC and
  offset instants retain their moment. A custom converter is invoked
  once per necessary input boundary, and its own failure is preserved.
- Convert finite bounds to UTC, reject initially reversed or equal
  bounds, then normalize precision. Distinguish subsequent collapse
  from initial emptiness, including the 600-nanosecond example.
- Validate every supplied window before union. A neighboring valid
  window must not hide an invalid input.
- Coalesce overlap and exact adjacency; preserve positive gaps. Check
  union, intersection and difference against independently enumerated
  bounded-tick membership sets.
- Preserve both unbounded sides and explicit finite DateTime extrema.
  An unbounded upper side includes DateTime.MaxValue; a finite excluded
  end at that value does not.
- Permit a traversal ending exactly at an interval end while rejecting
  departure at that end. Even zero-duration traversal requires admitted
  departure; it does not turn empty availability into a usable edge.
- Returned canonical values remain valid after caller input buffers
  change. Expose no writable array or borrowed temporary storage.

Required integration checks remain distinct: the existing UTC host
converter, actual DATETIME(6) storage, mutation idempotence and rollback,
fine AsOf SQL predicates, schema ranges and qualified native operations.
Pure CLR tests alone do not satisfy those checks. On 2026-10-29 the
independent Release run using SDK 10.0.403 and runtime 10.0.14 passed
63 UTC/precision cases and 3,017 interval-set cases. The complete current
core suite passed 3,164 cases with none failed or skipped and no reported
build warnings. The command was `dotnet test Doka.Graph.slnx --configuration Release`.
These are pure CLR results; native mapping and storage confirmation
remain outstanding.

## Pros and Cons of the Options

### Separate UTC input conversion and canonical stored availability

- Good, because a mapping can interpret external inputs consistently
  while respecting its existing native value-conversion boundary.
- Good, because consumers share exact half-open membership and set
  algebra without reconstructing the meaning from database syntax.
- Bad, because persistence must coordinate the input rule, host
  converter and stored precision rather than silently chaining them.
- Bad, because the union loses the original segmentation; withdrawing
  a contribution is not equivalent to subtracting its former interval.

### Require callers to pre-normalize every value and preserve window splits

- Good, because callers retain explicit original splits and can impose
  their own precision policy before invoking the library.
- Good, because the library needs less input-conversion configuration.
- Bad, because ordinary DateTime.UtcNow consumers must repeatedly know
  storage precision and can fail at otherwise routine write boundaries.
- Bad, because equivalent availability has many representations and
  each consumer must handle redundant overlap and adjacency consistently.

## More Information

#### Validation, algebra and ownership

A raw GraphTimeWindow carries an inclusive Start and exclusive End.
Null is an explicitly unbounded side, distinct from an omitted mutation
property. GraphTimePolicy establishes UTC and the declared stored
precision. A policy never repairs reversed, initially empty or collapsed
windows by swapping, extending, deleting or silently ignoring them.
The error classification keeps those causes distinguishable, together
with input/effective values where applicable; telemetry must not copy
those values into diagnostic tags.

GraphWindowSet contains canonical UTC values. Its operations are pure
mathematical set operations; the binding remains responsible for using
them only for the intended logical object and precision contract.
Queries use membership in those values, not a second hidden time policy.
An empty set and a fully unbounded interval are different values.

Overlapping and touching intervals of the same availability set become
maximal contiguous intervals after each input has been validated.
Replace, extend and withdraw remain explicit mutation intents. Set
difference may split an interval or remove all windows; neither result
implicitly removes the owning node, edge or its data.

This normalization is for availability. Independently identified host
rows or source contributions are not rewritten or deleted merely because
their effective time ranges overlap. Recurrence exclusions and count
rules retain their independently documented order.

#### Precision and integration boundaries

One .NET tick is 100 nanoseconds; a microsecond contains ten ticks.
The selected floor is arithmetic on UTC ticks. It is a product choice,
not a claim that every database uses the same implicit rounding mode.
The pure layer can retain exact tick windows; a configured storage role
selects its qualified precision. Provider date-range restrictions are
checked by the adapter without narrowing the entire core time axis.

Stored UTC reconstruction preserves ticks and establishes UTC Kind;
it does not reinterpret an already stored value as local input.
The EF adapter must preserve a compatible host ValueConverter and avoid
applying external input conversion twice. No arbitrary converter is
assumed semantically equivalent solely because it compiles.

Through-availability requires continuous coverage of the half-open
traversal interval, plus membership of its departure instant. Arrival
at an excluded end is allowed because that end is not consumed. This
does not grant waiting, pick a duration profile or establish FIFO;
those are separate journey rules.

### Re-evaluation Triggers

- A concrete consumer requires retaining empty stored intervals rather
  than representing no availability as an empty collection.
- A new native precision or date range cannot preserve the declared
  input and membership contract through the current adapter boundary.
- A host contribution model needs identity-preserving window changes
  beyond mathematical availability union and difference.
- An intended optimization would reduce fine journey/request values or
  run input conversion inside each traversal step.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: Recorded the earlier explicit UTC, precision, half-open/unbounded interval and window-operation choices.
  This is the recording date, not an invented historical approval timestamp.
  Native integration confirmation remains outstanding.
- 2026-10-29: Independent pure CLR confirmation passed for UTC/precision and canonical interval algebra.
  The record remains accepted because its required native integration confirmation is still outstanding.

- 2026-11-03: Clarified current status wording outside the original history: accepted design and runtime
  confirmation are separate; the original recorded history remains intact.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Updated links to documents that moved or were merged within the
  repository; the decision is unchanged.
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

- [GraphTimePolicy](../../src/Doka.Graph/Validity/GraphTimePolicy.cs) owns UTC interpretation and declared stored precision.
- [GraphTimeWindow](../../src/Doka.Graph/Validity/GraphTimeWindow.cs) supplies raw bounds; [GraphTimeException](../../src/Doka.Graph/Validity/GraphTimeException.cs) preserves classified input failures.
- [GraphWindowSet](../../src/Doka.Graph/Validity/GraphWindowSet.cs) implements canonical set algebra and precise membership/coverage.
- [UTC tests](../../tests/Doka.Graph.Tests/Validity/GraphTimePolicyTests.cs) and [window-set tests](../../tests/Doka.Graph.Tests/Validity/GraphWindowSetTests.cs) include independent predicate and tick-set expectations.

The independent pure execution results are recorded under Confirmation.
Confirmation of the native adapter paths is still outstanding. Existing contract
groups in [D-005](D-005-contract-and-acceptance-case-traceability.md) include
V010, V014, V020-V021, V046, V050, V060, V070, V072, V074, V076-V078, V094,
V102, V106, V114 and V118. Pure behavior is tested in the core tests; native
mapping, storage, mutation and journey behavior in the native and provider
tests.

### Sources

- [Microsoft: DateTime.ToUniversalTime](https://learn.microsoft.com/en-us/dotnet/api/system.datetime.touniversaltime?view=net-10.0) (primary source; retrieved 2026-10-29)
- [Microsoft: DateTime.Ticks](https://learn.microsoft.com/en-us/dotnet/api/system.datetime.ticks?view=net-10.0) (primary source; retrieved 2026-10-29)
- [Microsoft: DateTimeOffset.UtcDateTime](https://learn.microsoft.com/en-us/dotnet/api/system.datetimeoffset.utcdatetime?view=net-10.0) (primary source; retrieved 2026-10-29)
- [MariaDB: DATETIME supported precision and values](https://mariadb.com/docs/server/reference/data-types/date-and-time-data-types/datetime) (primary source; retrieved 2026-10-29)
- [Boehlen, Snodgrass and Soo: Coalescing in Temporal Databases, VLDB 1996](https://www2.cs.arizona.edu/~rts/pubs/VLDB96.pdf) (primary source; retrieved 2026-10-29)
