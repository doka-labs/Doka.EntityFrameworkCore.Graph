---
id: D-024
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Exact duration profiles, defined coverage and discrete FIFO qualification"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-024 -- Prepare exact duration functions and prove effective FIFO separately

## Context and Problem Statement

The accepted duration contract supports direct shared or per-edge constants
and explicitly selected finite constant/affine profiles. Raw durations are
nonnegative, including zero. Every available departure needs one duration;
outside availability, a definition need not exist. Computed fractions are
rounded up once per traversal to full .NET ticks.

General nonFIFO profiles remain allowed. FIFO is an explicitly checked
stronger promise, not an assumption inferred from a few sample departures.
Coverage, raw validity, effective arrival order and native representability
are distinct responsibilities.

This decision implements duration preparation and evaluation. The complete
journey solver, repeated duration sources and native mapping remain separate
consumers of the same rules.

## Decision Drivers

- Preserve exact raw functions and round only their computed duration.
- Avoid rejecting valid reference coefficients outside a section's domain.
- Detect conflicting definitions before rounding can hide a difference.
- Prove effective discrete FIFO within and between sections.
- Share the existing finite UTC axis without another MaxValue sentinel.
- Retain a compact immutable normal form without caller-buffer ownership.
- Keep constant durations direct and ordinary graph queries free of profiles.

## Considered Options

- Exact prepared sections with separate coverage and FIFO proofs
- Sample departures and infer profile validity or FIFO
- Use native floating arithmetic and rounded-value conflict checks

## Decision Outcome

Chosen option: "Exact prepared sections with separate coverage and FIFO proofs", because
the defined functions and tick-domain endpoints admit complete checks while
preserving the accepted general nonFIFO behavior.

Preparation owns normalization, raw validation, conflict resolution and
immutable normal form. Duration arithmetic owns exact evaluation and native
projection. Coverage checks needed availability; FIFO checks the defined
profile. Departure planning, waiting, dominance and journey optimality stay
outside this component.

### Consequences

- Good, because a valid affine reference value can be negative outside its
  section without creating a negative duration at a defined departure.
- Good, because exact equal representations and redundant overlap can be
  handled without weakening single-duration semantics.
- Good, because a profile can be nonFIFO and valid; only a requested FIFO
  guarantee rejects that arrival ordering.
- Bad, because raw value, ceiling, coverage and arrival order require
  independent validation instead of a single convenient scalar check.
- Bad, because a native TimeSpan projection can fail for a mathematically
  valid exact internal value.
- Bad, because an immutable profile proof does not certify later unchecked
  host changes or a new data version.

### Confirmation

Independent test arithmetic uses rational BigInteger expectations and
explicit small tick enumeration, not production helper reuse. Required
cases include negative fractions before ceiling, one-time rounding of 3/2,
long.MinValue rate normalization, large coefficients and projection errors.

Normal-form cases distinguish equivalent origins/rates, exact one-tick
agreement, raw differences hidden by equal ceilings, multi-tick conflicts,
contact boundaries, caller-buffer mutation and empty operational domains.
Coverage checks empty/missing/gapped definitions and the last included
tick. FIFO checks finite negative-slope counterexamples, cross-section
and cross-gap failures, genuine infinities and finite M+1.

On 2026-10-29 the independent shared Release run with SDK 10.0.403 and
runtime 10.0.14 passed 56,253 cases without failures, skips or reported
build warnings. The duration component accounts for 24,772 cases:
19,378 arithmetic, 4,330 FIFO, 1,033 coverage and 31 profile cases. The
command was `dotnet test Doka.Graph.slnx --configuration Release`.

Review added fractional one-tick equality with different denominators,
large FIFO coefficients, strict domain-precision forwarding and a FIFO
violation at a later section boundary. A separate case checks one
availability window jointly covered by different touching functions.
Prepared sections also derive their exposed window from the finite range
and an infinity flag, removing duplicate retained bounds. This confirms
the representation change and tested behavior; it is no measured speed
or byte-size claim.

These checks do not establish completed journeys, recurring duration
qualification or native provider support. No hardware-dependent
performance gate is used.

## Pros and Cons of the Options

### Exact prepared sections with separate coverage and FIFO proofs

- Good, because linearity and the discrete tick axis give complete domain
  checks rather than a probabilistic sample.
- Good, because prepared arrays localize changes to numeric rules and
  avoid repeated normalization during search.
- Bad, because endpoint, overlap and representability proofs must remain
  explicit and be consumed by the actual evaluator.

### Sample departures and infer profile validity or FIFO

- Good, because exhaustive sampling of a deliberately tiny fixture is an
  independent test oracle.
- Bad, because a finite production sample can miss a negative value,
  boundary discontinuity or nonFIFO step.
- Bad, because hidden sample spacing changes the promised semantics.

### Use native floating arithmetic and rounded-value conflict checks

- Good, because the representation offers familiar operations.
- Bad, because approximation can alter duration, equality and arrival order.
- Bad, because equal rounded durations do not prove equal raw definitions,
  and repeated rounding does not implement one final ceiling.

## More Information

#### Exact single-section arithmetic

For departure t, UTC origin o, base duration ticks b, signed change p and
positive elapsed ticks q:

```text
raw(t)       = (b*q + p*(t-o)) / q
duration(t)  = ceil(raw(t))
arrival(t)   = t + duration(t)
```

Reject negative raw duration before ceiling. A negative fraction must not
become an implicit zero. Constant tick values remain unchanged.

Normalize p/q once with a positive denominator. Do not take long.MinValue's
absolute value in long. With c=b*q-p*o, equal normalized (p,q,c) describe
the same raw affine function without a 189-bit cross-product.

For DateTime ticks t and o between zero and M, where M<2^62:

```text
|b*q|       < 2^126
|p*(t-o)|   < 2^125
|q*t|       < 2^125
```

The single-section duration and arrival numerators therefore fit Int128
strictly. This proof does not authorize arbitrary expression composition.
Quotient/remainder ceiling avoids an overflowing numerator-plus-q-minus-one
intermediate.

Native projection has a nonthrowing Try boundary and a classified explicit
failure. Internal exact values remain available to the journey consumer.
A failed native projection is not permission to discard a transition and
report NoRoute.

#### Definitions, overlap and normal form

Normalize and validate every raw interval before merging can hide reversed,
empty or precision-collapsed input. A valid raw interval with no representable
DateTime departure can be omitted from the executable array after validation;
the caller's data remains unchanged.

The base coefficient is a value at the reference origin, not necessarily at
a defined departure. The actual defined function must be nonnegative.
A negative constant actual duration remains invalid.

Equal raw affine functions can merge overlap and contact. Different functions
on two or more overlapping ticks conflict: two affine functions agreeing at
two distinct ticks would already be identical. On exactly one overlapping
tick, exact raw agreement is sufficient for a unique duration there. Keep
one definition for that redundant tick and both functions elsewhere.

For the one-tick comparison, compare integer quotients first and then the
fractional remainders. Each remainder is smaller than a positive long
denominator, so their cross-products fit below 2^126. Equal ceilings alone
are never sufficient.

Different functions meeting at an excluded boundary stay separate; the
right-hand section owns the boundary. GraphWindowSet can represent domains,
but must not merge away their associated duration functions.

#### Coverage and effective FIFO

Coverage means every available DateTime departure has one defined duration.
An empty profile covers empty availability. Undefined needed values do not
receive zero or a substitute. A two-pointer check over canonical finite
ranges avoids constructing an extra subtraction result.

For a contiguous defined integer range L through U, put k=p+q:

```text
arrival(t) = ceil((c+k*t)/q)
```

If k>=0, within-section FIFO is proved. If k<0, effective arrivals are
nonincreasing, so FIFO holds exactly when arrival(L)==arrival(U). They then
remain constant throughout this finite range. Thus slope below -1 does not
automatically fail:

```text
raw(t)=3-3t/2 on 0,2): arrivals3,3   -> FIFO
raw(t)=3-3t/2 on [0,3): arrivals3,3,2 -> nonFIFO
```

The last defined arrival of one section must also not exceed the first of
the next, including across profile gaps. This is the profile-level stronger
guarantee; narrowing current availability does not alter that profile proof.
Coverage remains a separate requirement.

#### Shared axis and later consumers

The existing GraphTickRange owns finite operational [0,M+1) coverage.
M+1 is a finite excluded boundary, not positive infinity. The primitive has
one physical owner in Validity and is also consumed by recurrence sources.

Repeated duration profiles need original occurrence indices and phase to
shift their origins. Pure availability union does not retain that meaning.
That consumer must reuse or promote the actual recurrence selection owner,
not clone period/calendar arithmetic or merge different duration functions.

### Re-evaluation Triggers

- A new duration expression exceeds the single-section arithmetic proof.
- A native route cannot preserve raw equality, one-time ceiling or coverage.
- A repeated duration consumer needs indexed selection metadata.
- Whole-footprint evidence exposes avoidable section copies or preparation.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Recording context: after focused exact
  arithmetic, coverage and discrete FIFO review.
- 2026-10-29: Clarified exact one-tick agreement and validated empty
  operational domains under the existing unique-duration contract.
- 2026-11-03: Normalized the initial history phrase to the repository MADR profile;
  retained the original recording context and subsequent evidence without changing status.
- 2026-11-03: An invalid status change from proposed to accepted was recorded without decision-maker approval.
- 2026-11-03: An acceptance without decision-maker approval was recorded after source and design review.
  Implementation and review-remediation authorization was incorrectly treated as acceptance authority;
  the [decision audit records the source basis. Runtime qualification and personal source review/commit selection remain separate.

- 2026-11-03: Withdrew the invalid acceptance recorded above; status restored to proposed. Implementation and review-remediation authorization did not authorize formal decision acceptance. The prior entry is retained as history, not as valid approval. Dominic Kalkbrenner has not accepted this technical proposal.

- 2026-11-19: MADR date now tracks the latest actual update; original recording and approval history
  are retained.
- 2026-11-28: Removed links to working files that are no longer part of the
  repository; the decision and the earlier history are unchanged.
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

### Implementation References

The [public profile](../../src/Doka.Graph/Durations/GraphDurationProfile.cs)
uses [preparation](../../src/Doka.Graph/Durations/GraphDurationPreparation.cs)
and [exact arithmetic](../../src/Doka.Graph/Durations/GraphDurationArithmetic.cs).
[Prepared sections](../../src/Doka.Graph/Durations/GraphPreparedDurationSection.cs)
retain one domain representation; [coverage](../../src/Doka.Graph/Durations/GraphDurationCoverage.cs)
and [FIFO](../../src/Doka.Graph/Durations/GraphDurationFifo.cs) are separate
consumers of that immutable normal form.

Executed checks are the
[arithmetic tests](../../tests/Doka.Graph.Tests/Durations/GraphDurationArithmeticTests.cs),
[profile tests](../../tests/Doka.Graph.Tests/Durations/GraphDurationProfileTests.cs),
[coverage tests](../../tests/Doka.Graph.Tests/Durations/GraphDurationCoverageTests.cs)
and [FIFO tests](../../tests/Doka.Graph.Tests/Durations/GraphDurationFifoTests.cs).
[Finite UTC coverage](D-023-utc-recurrence-and-coverage.md) owns the shared
axis and recurrence boundary. The full duration, coverage, rounding and
FIFO obligations remain in
[D-005](D-005-contract-and-acceptance-case-traceability.md).
Complete journeys and native qualification are not established here.

Evidence basis: Repository contract and mathematical derivation only.

### Sources

- No external sources; repository evidence only.
