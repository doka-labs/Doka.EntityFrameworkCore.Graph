---
id: D-020
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Exact long/decimal path sums and lossless fixed-width arithmetic comparison"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-020 -- Retain exact cost references and qualify lossless compact arithmetic

## Context and Problem Statement

The accepted weighted-path contract uses typed long and decimal costs.
Nonnegative costs including zero are ordinary; signed costs are selected
explicitly. A minimum is ordered by exact total cost and then edge count.
Native decimal arithmetic can round an intermediate value. Overflowing a
fixed-width prefix can also discard a route that later becomes optimal
after a negative contribution. Neither behavior preserves the contract.

The user selected a BigInteger reference together with an implemented,
compared and qualified fixed-width candidate that widens without loss.
That comparison does not predetermine a production winner. This record
restates that accepted numerical contract and its evidence obligations.

## Decision Drivers

- Preserve exact input values, sums, ordering and negative-cycle signs.
- Keep large intermediate values even when the final result is small.
- Return the declared long or decimal result exactly, with a distinct
  failure if the proved optimum cannot be represented.
- Decode and project decimal values under one authoritative rule.
- Keep host weights native and unweighted paths free of cost state.
- Compare total value-record, limb, copying and algorithm costs before
  selecting an arithmetic optimization.

## Considered Options

- Exact reference with a losslessly widening fixed-width candidate
- BigInteger reference only
- Native fixed-width arithmetic with rounding or saturation

## Decision Outcome

Chosen option: "Exact reference with a losslessly widening fixed-width candidate", because
it preserves an independent exact baseline while making the agreed
optimization comparison concrete and reversible under its qualifications.

Integer reference sums use BigInteger. Decimal reference sums use a
signed exact integer coefficient and decimal scale. The candidate uses
checked fixed-width operations, with Int128 as the initial concrete
implementation, and promotes from the original operands before an
alignment, addition, subtraction or negation can lose information.

The public profiles remain long and decimal. No general numeric-system
extension, epsilon, floating approximation or public strategy switch is
introduced. The reference remains the normal path until the complete
comparison justifies a qualified selection.

### Consequences

- Good, because very large prefixes and tiny contributions retain their
  mathematical meaning through later compensation and cycle checks.
- Good, because reference and candidate consume one decoder/projection
  contract instead of drifting into different decimal interpretations.
- Good, because ordinary integer weights do not acquire a decimal scale
  and ordinary decimal values need not be expanded to scale28 eagerly.
- Bad, because exact arithmetic can need dynamic integer limbs and wider
  labels; fixed-width candidates also add representation branches.
- Bad, because a candidate may allocate fewer limbs while increasing
  every retained label's stride. Both effects belong in the comparison.
- Bad, because a final exact optimum outside the declared result type
  must fail rather than selecting a worse representable route.

### Confirmation

Required pure tests use independent mathematical expectations:

- Preserve every native long and decimal input, including minimum and
  maximum values, mixed scales, positive/negative zero and equal values
  represented as 1,1.0 and 1.00.
- Evaluate `(10^28 + 10^-28) - 10^28` as exactly `10^-28`.
- Retain tiny negative differences following large values; a native
  rounded intermediate must not erase a negative cycle contribution.
- Promote before checked addition, subtraction, negation or scale
  multiplication overflows. Compare promoted and small representations
  exactly, with compatible equality and hashing where provided.
- Preserve large intermediate sums that later cancel to representable
  long or decimal values.
- Reject a final nonrepresentable result distinctly, without rounding,
  saturation or substituting a more expensive route.
- Remove decimal trailing zeros only without changing value when that
  makes a final coefficient/scale exactly representable.

Reference/candidate agreement supplements these expectations; it cannot
validate a decoder defect shared by both. Solver proof, source-target
negative-cycle relevance, final-only projection and native SQL behavior
require separate operation-level tests. Diagnostic comparisons remain
manual and have no hardware/load-dependent pass thresholds.

## Pros and Cons of the Options

### Exact reference with a losslessly widening fixed-width candidate

- Good, because the reference supplies simple exact semantics and the
  candidate can be qualified under the same input/result contract.
- Good, because common small sums may avoid dynamic coefficient storage
  without losing exact large-value behavior.
- Bad, because promotion, representation comparison and value-record
  size add code and memory that must justify themselves in real workloads.
- Bad, because agreement alone is not an independent mathematical oracle.

### BigInteger reference only

- Good, because framework integer arithmetic supplies a straightforward
  exact baseline and already adapts its own storage for small values.
- Good, because fewer custom representation transitions need review.
- Bad, because it would omit the explicitly commissioned optimization
  candidate and leave its full-footprint trade-off unexamined.
- Bad, because decimal decoding, scale management and exact final
  projection remain library responsibilities even with BigInteger.

### Native fixed-width arithmetic with rounding or saturation

- Good, because the representation is small and uses familiar native
  operators with little custom state.
- Good, because it can fit domains with separately imposed sufficient
  bounds when their exactness has actually been proved.
- Bad, because rounding or saturation without such proof changes path
  order, equality and the sign of small cycle contributions.
- Bad, because a later conversion to BigInteger cannot reconstruct
  information already discarded by an earlier native operation.

## More Information

#### Decimal representation and result boundary

Decimal.GetBits supplies the 96-bit magnitude, sign and scale. Decode
those components using a stack span. BigInteger's decimal conversion,
including CreateChecked with a decimal source, truncates fractions;
it is not an exact decimal decoder.

Scale alignment is integer multiplication by a power of ten. It may
require more bits than either input, so the candidate must widen before
that multiplication overflows. Numeric equality is independent of scale
or representation. There is no epsilon and no general currency meaning.

Only the proved winning total is projected to its declared public type.
Decimal projection retains the exact value and can reduce trailing-zero
scale before constructing a valid 96-bit coefficient. A failed projection
is a numeric result failure, distinct from no route or no finite minimum.
The arithmetic primitive itself does not prove that a value is optimal;
that responsibility belongs to the solver consuming it.

If byte serialization is used internally, TryWriteBytes supplies only
its actual written bytes. Unwritten stack memory must not be interpreted
as zero or as part of the coefficient.

#### Comparison and ordinary operation

The candidate's compact coefficient is not automatically a compact
complete state. Record stride, representation fields, retained limbs,
promotion, copies, priority comparisons and reconstruction are measured
together. BigInteger is a value type and does not invariably allocate a
separate object for every operation; no universal allocation claim is
made from its type name.

The comparison rubric in
[D-004](D-004-maintainability-review-of-candidates.md) applies, particularly
V09. Concrete change scenarios must show that numeric rules have one
owner consumed by both representations and their solvers. No native
SUM, cast or database decimal column is presumed equivalent without
qualification. Unweighted operations do not construct these values.

### Re-evaluation Triggers

- The full comparison demonstrates a qualified end-to-end advantage or
  disadvantage for the candidate, including its retained value stride.
- A new solver cannot preserve exact scale/order through its native or
  in-memory state boundary.
- A runtime change alters an API behavior or measured representation
  cost used by a selected optimization.
- A concrete consumer requires a numeric profile beyond long/decimal;
  this is a new product decision rather than an implicit generic promise.

### Decision History

- 2026-10-29: Decision recorded with status proposed.
- 2026-10-29: Status changed from proposed to accepted.
- 2026-10-29: Recorded the earlier explicit long/decimal exact-arithmetic and widening-candidate comparison choices.
  This does not declare Int128 the production winner or invent an earlier approval date.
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

The implemented references are
[ExactInteger](../../src/Doka.Graph/Costs/ExactInteger.cs) and
[ExactDecimal](../../src/Doka.Graph/Costs/ExactDecimal.cs). The candidates
are [CompactInteger](../../src/Doka.Graph/Costs/CompactInteger.cs) and
[CompactDecimal](../../src/Doka.Graph/Costs/CompactDecimal.cs).
[DecimalCoefficient](../../src/Doka.Graph/Costs/DecimalCoefficient.cs)
owns decoding, exact projection and representation-independent hashing.
The decimal candidate consumes the compact integer arithmetic rather
than maintaining another promotion implementation.

On 2026-10-29 an independent Release run with SDK 10.0.403 and runtime
10.0.14 passed all 31,481 shared core cases, including the 134
[numeric cases](../../tests/Doka.Graph.Tests/Costs/ExactCostTests.cs).
These include both signed multiplication boundaries, comparisons with
large negative expanded values, late nonzero decimal remainders, native
rounding counterexamples and exactly compensated large prefixes. No
cases failed or were skipped. The command was
`dotnet test Doka.Graph.slnx --configuration Release`.

Read-only functional, performance and test reviews covered this numeric
component; the three identified test gaps were closed and re-reviewed.
This verifies arithmetic behavior exercised by these cases. It does not
establish solver correctness or select the compact candidate on footprint.

Provisional weighted labels consume nonthrowing Try projection. The same
authoritative representability proof serves final projection, which still
throws GraphCostRangeException for a proved nonrepresentable winner.
Thirteen additional numeric cases and a weighted consumer probe protect
that separation without expected exceptions or timing thresholds.
Relevant accepted groups in
[D-005](D-005-contract-and-acceptance-case-traceability.md) include V005,
V019, V073, V095, V099, V105, V123 and V125. Full solver and V09
comparison confirmation remain outstanding.

### Sources

- [Microsoft: Decimal.GetBits](https://learn.microsoft.com/en-us/dotnet/api/system.decimal.getbits?view=net-10.0) (primary source; retrieved 2026-10-29)
- [Microsoft: BigInteger.CreateChecked](https://learn.microsoft.com/en-us/dotnet/api/system.numerics.biginteger.createchecked?view=net-10.0) (primary source; retrieved 2026-10-29)
- [Microsoft: BigInteger.DivRem](https://learn.microsoft.com/en-us/dotnet/api/system.numerics.biginteger.divrem?view=net-10.0) (primary source; retrieved 2026-10-29)
- [Microsoft: BigInteger.TryWriteBytes](https://learn.microsoft.com/en-us/dotnet/api/system.numerics.biginteger.trywritebytes?view=net-10.0) (primary source; retrieved 2026-10-29)
- [.NET 10.0.0 BigInteger implementation](https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/libraries/System.Runtime.Numerics/src/System/Numerics/BigInteger.cs) (primary source; retrieved 2026-10-29)
- [.NET 10.0.0 Int128 implementation](https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Int128.cs) (primary source; retrieved 2026-10-29)
