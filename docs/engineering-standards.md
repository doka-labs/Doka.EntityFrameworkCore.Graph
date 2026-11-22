# Engineering Standards

As of November 19, 2026. This self-contained English catalog adopts the
central Engineering Standards snapshot identified in the
[Graph application record](engineering-standards-application.md).
The application record distinguishes common rules, retained Graph policies,
and separately authorized tooling; it is not a second independent rule catalog.

## Contents

- [Scope and Evolution](#scope-and-evolution)
- [Language and Preserved Contracts](#language-and-preserved-contracts)
- [Maintainability and Resource Use](#maintainability-and-resource-use)
- [Maintainability Through Clear Responsibilities](#maintainability-through-clear-responsibilities)
- [Organization in Vertical Slices](#organization-in-vertical-slices)
- [Functional and Data-Oriented Programming Style](#functional-and-data-oriented-programming-style)
- [Pattern Matching and Switch Expressions](#pattern-matching-and-switch-expressions)
- [Spans and Loops](#spans-and-loops)
- [Extension Methods and Extension Blocks](#extension-methods-and-extension-blocks)
- [CSharp Ground Rules and Dependencies](#csharp-ground-rules-and-dependencies)
- [Async and Cancellation](#async-and-cancellation)
- [Concurrency and Shared State](#concurrency-and-shared-state)
- [Comparison Rules and Culture-Independent Formats](#comparison-rules-and-culture-independent-formats)
- [Error Handling and Resource Cleanup](#error-handling-and-resource-cleanup)
- [API Documentation and Why Comments](#api-documentation-and-why-comments)
- [Formatting and Blank Lines](#formatting-and-blank-lines)
- [Tests and Arrange Act Assert](#tests-and-arrange-act-assert)
- [README and Further Documentation](#readme-and-further-documentation)
- [Decision Documentation with MADR 4.0](#decision-documentation-with-madr-40)
- [Scope of Work and Introduction Sequence](#scope-of-work-and-introduction-sequence)
- [Evidence and Technical Sources](#evidence-and-technical-sources)

## Scope and Evolution

This project-neutral catalog describes the agreed standards for
architecture, implementation, APIs, tests, samples, and documentation.
It is self-contained and intended as a foundation for other projects
and subsequent additions.

This catalog governs implementation work, including implementation architecture,
code, APIs, tests, samples, and the documentation of that implementation.
In this form, it does not govern product specification. It does not select
product features or turn implementation choices into product requirements.
Specification defines purpose, behavior, scope, inputs, outputs, and guarantees;
implementation applies these standards to deliver that agreed contract.
The catalog does not require specification to enumerate every implementation
detail or obtain a separate product decision for each such detail.

The general rules apply regardless of the technology in use.
CSharp, .NET, EF, and SQL rules apply wherever those technologies
are used. This does not require every project to use those technologies.

Mandatory requirements, preferred forms of expression, and
project-specific decisions remain distinguishable. A preference is
applied deliberately; domain or technical reasons for a departure
are made traceable. Existing commitments and accepted contracts
are not silently narrowed.

When adopting the catalog, responsible maintainers and an authoritative
version are designated. Additions receive a date and rationale;
project-specific deviations are documented as such.
The catalog remains extensible. Storing it does not authorize
implementation, infrastructure, or publication work.

The November 8, 2026 additions clarify the agreed handling of recurring
IDE suggestions: preserve exact types, storage, ownership, cancellation,
and query contracts while choosing clear modern syntax. They document
verified equivalents and narrowly scoped exceptions; adopting a preference
does not authorize unrelated runtime, dependency, or workflow changes.

The November 9, 2026 additions clarify topic-partial nesting and explicit
assembly declarations. They keep IDE organization discoverable without
per-file maintenance or changes to compilation, metadata ownership, or
the library's service-registration role. They also clarify preserving
interpretable expression trees when C# 14 can select a span overload.

The November 17-19, 2026 additions define method/file size guidelines,
prefer equivalent `All` predicates, qualify recurring inspection groups,
preserve explicit constructors and property mutability, and distinguish
localized artifacts from technical repository prose. MADR `date` again
means the latest actual decision update. Repository cleanup profiles are
checked against the maintainer's current global Custom profile before
adoption, with the deliberate Markdown exclusion retained.

## Language and Preserved Contracts

All authored project and repository content uses US English. This applies
to code and identifiers, comments, API/XML documentation, README files,
ADRs and other documentation, as well as human-readable messages,
samples, benchmarks, and helper programs. German is allowed only in
conversation and in Markdown outside project repositories.
New and revised content also follows this rule.

Actual protocol and machine identifiers, IDs, keys, tags, and
domain-relevant test payloads are not translated as prose.
Their documented contract and meaning remain intact.
Human-readable explanations and messages do not become exceptions
merely because they appear in code or test files.

A product that explicitly supports additional languages may use them in
designated localization resources, localized interface text, language-specific
fixtures, or separately agreed documents. Its decision record identifies
the BCP-47 language tags, source and fallback languages, and affected artifacts.
Code, identifiers, comments, technical documentation, decision records, and
commit messages remain US English. The explicitly localized artifacts use
UTF-8 and are exempt from the repository's ASCII rule. This permission does
not introduce an additional supported language into Graph automatically.

## Maintainability and Resource Use

The commissioned functionality must be implemented in full to
state-of-the-art and enterprise standards. Maintainability, optimized
performance, and memory efficiency are mandatory design,
implementation, and review criteria. The software should impose
as little additional resource overhead as possible on its users.

Algorithms, data structures, allocations, buffer limits, object lifetimes,
database access, and transferred data volumes are considered from the
outset. Non-obvious optimization decisions must make their rationale
clear. Performance and memory claims require appropriate evidence;
measurements remain diagnostic.

These standards exclude automatic performance gates that depend on
hardware or system load, including in ordinary local test runs.
This exclusion reduces neither the performance requirements nor
the obligation to provide meaningful functional evidence.

In particular, CPU time, wall-clock time, latency, throughput, or their
relative changes must not fail a run through pass/fail thresholds
that depend on hardware or system load.

The same boundary applies to hidden test or cleanup deadlines:
CPU or wall-clock limits must not be disguised as functional tests.
Deterministic functional checks and resource or work limits remain
permitted when they verify the agreed contract rather than the
speed of the executing machine.

Execution budgets and test or cleanup limits must not conceal errors,
incomplete work, or inefficient implementations. Fix the cause and keep
genuinely agreed functional bounds explicit. Raising, lowering, or adding
a limit does not replace a correction.

Benchmarks use BenchmarkDotNet, run in isolation, and are started
explicitly both locally and in CI. They are not implicitly attached
to ordinary build, test, or cleanup flows.
Their measurements serve diagnosis and do not create pass/fail gates
that depend on hardware or system load.

Additional CPU time, GC pressure, initialization costs, and persistently
held resources should remain as low as possible. Avoidable software
overhead should be secondary when profiling a realistic application.
Unavoidable IO is reported separately; resulting round trips, database
work, data transfer, lock duration, and maintenance of derived structures
remain part of the resource assessment.

## Maintainability Through Clear Responsibilities

Maintainability means clear, strict separation of tasks and areas,
a central definition of shared rules, and localized changes.
The number of supported cases, input forms, parsers, or components
alone does not measure good or poor maintainability. A smaller
feature set or shorter implementation path does not establish
better maintainability.

- Each responsibility has a traceable owning area.
  A coordinating entry point binds inputs and delegates to the
  responsible components. Syntax processing, validation, domain
  processing, and provider-specific persistence are clearly separated.
  A coordinating component does not reimplement those rules.
- Shared semantics and genuinely shared logic are maintained once
  in their owning area and used by their consumers.
  The same method or rule is not independently recreated in multiple
  places. A shared foundation or component within the product prevents
  such duplication and divergence in domain behavior.
- Different responsibilities remain separate even when several
  are required. Different grammars may each have their own parser.
  Multiple input forms with shared syntax rules may be processed
  by a centrally maintained parser. Both forms can be maintainable;
  a universal abstraction for different domain rules is not required.
- A rule is changed at its authoritative location. The effects on
  all affected consumers are checked in a controlled manner. The goal
  is traceable dependencies and localized adjustments; this does not
  portray unavoidable changes to distinct contracts as a change
  in a single location.
- More supported behavior requires appropriate structure and tests.
  Its count alone justifies neither omitting promised features
  nor replacing them with a narrower contract.

Recommendations for domain alternatives must be justified by their
requirements, invariants, and effects. A concrete maintainability
assessment identifies responsibilities, effects of changes,
coupling, and duplication risks. Claiming that an alternative is easier
to maintain because it has fewer cases is insufficient.

Domain meaning and shared value contracts remain separate from
specific persistence, transport, and provider technologies. Adapters
implement that meaning through their technical capabilities. Different
native execution paths are possible; a SQL translation or database
constraint does not establish independent, additional domain semantics.

Optional capabilities are activated selectively. The ordinary
processing path uses only the data and state needed for its operation.
Shared identities, domain invariants, and units of work remain
consistent across the participating areas.

The separation describes responsibilities. It requires neither a
class or runtime instance per task nor additional intermediary layers.
A shared foundation follows the product boundaries actually agreed.
Using another project as a reference does not automatically introduce
shared source components, dependencies, or tools.

Use approximately 40 lines per method, counted from its signature through its
closing brace, and approximately 400 lines per file as review guidelines,
not hard gates. A linear coordinator of named steps may moderately exceed
the guideline. Clear excess is decomposed by responsibility: long operations
into named steps, substantial exclusively owned shared state into a run owner,
large public APIs into topic partials, and unrelated types into separate files.
A justified exception, such as a parser loop whose decomposition adds work per
character or cell, has a concrete WHY. Do not introduce helpers or allocations
solely to meet a line count.

## Organization in Vertical Slices

The preferred code organization follows coherent features and
use cases as vertical slices. Related processing, validation,
data types, and helpers remain discoverable alongside their feature.
A primary repository-wide grouping by purely technical categories
such as `Services` or `Interfaces` does not follow this preference.
An interface belongs with the contract it owns.

Logical responsibility and dependency boundaries remain mandatory
within this organization. A slice does not automatically mix parsing,
domain rules, coordination, and native persistence. Shared rules
are maintained in their clearly bounded area used by all consumers;
slices do not copy them. Provider and EF boundaries remain intact.
This organization introduces neither new package boundaries nor a
class per task or an additional dispatch framework.

Topic partials remain discoverable under their owning main source file in
the IDE. Use one `Compile Update` wildcard per genuine partial family with
`DependentUpon` naming the existing main file, rather than one item per
current topic file. Do not include files a second time or group unrelated
types merely because their filenames share a prefix. Linked shared sources
retain their actual consuming-project paths and logical folder ownership.
The metadata changes navigation, not compilation order or runtime ownership.

Explicit assembly declarations belong in `Properties/AssemblyInfo.cs` for
their actual consuming assembly. Shared declarations have one authoritative
source linked into their consumers; they are not copied into parallel owners.
SDK-generated package/version metadata remains configured through the SDK.
An assembly file does not justify inventing attributes or registering a
service category the library does not implement. Existing friend-assembly,
test-fixture, parallelization, and design-time metadata retain their exact
contracts when their declarations are moved.

## Functional and Data-Oriented Programming Style

Explicit data flows and small, composable functions that can be
meaningfully aggregated in the domain are preferred. Domain
calculations and rules should be pure functions with explicit inputs
and results wherever possible. IO and other side effects reside
at their clearly assigned boundaries. Hidden mutable global state
is avoided.

Data shapes and processing follow the required access patterns.
Only required fields and states are processed. Immutable operation
descriptions and clear ownership support composition. Locally and
exclusively owned work buffers and search state may be mutated
efficiently; functional composition does not require a copy at every
processing step. Nor does it require a LINQ chain, closure, or
additional function objects per element.

Idempotent behavior is preferred where it fits the domain contract:
repetition has the same domain effect as the first execution.
This differs from the determinism of a pure function. For example,
a normalization may explicitly satisfy `N(N(x)) = N(x)`;
this does not automatically make an aggregation idempotent.
Domain-relevant ordering, exact arithmetic, and grouping rules
remain intact during composition and aggregation.

Previously agreed explicit creation operations with generated
identities retain their meaning. The style preference introduces
neither automatic coalescing of such calls nor a new retry commitment.
IO, mutations, and their repeatability are identified in the
respective contract.

## Pattern Matching and Switch Expressions

Pattern matching is preferred wherever it appropriately expresses
the required null, type, value, or structural check. This includes
`is null`, `is not null`, declaration/type patterns, property patterns,
and appropriate relational and logical patterns. Required values
are bound directly through the pattern where possible.

Existing code is checked for applicable IDE pattern-matching suggestions,
not only new code. Typical candidates include an `as` cast followed by a
null check, a type test followed by a cast, repeated constant comparisons,
and a null check followed by a suitable property check. Convert each
confirmed equivalent case to a declaration, property, constant, relational,
or logical pattern. An IDE suggestion is a review candidate, not proof
of equivalence: verify the actual types, null behavior, operator binding,
short-circuiting, getter calls, and access costs. Do not apply a blanket
text replacement or add a suppression merely to retain an avoidable form.
In particular, preserve the runtime numeric type when replacing a type test
and a comparison on a boxed value: `value is long and > 128` retains a
`long` restriction; `value is > 128` against `object` would test an `int`.
A method such as `Equals` retains its dispatch semantics; a constant pattern
is not an automatic substitute. Nullable value captures retain their
unwrapped type, for example `is { } remaining and > 0`.
Required runtime boundary validation remains even for non-nullable annotations:
a Host-supplied record can contain invalid null members at runtime. Review
whether an IDE redundancy diagnostic proves actual runtime safety before
removing such guards; retain a precise WHY and local inspection guard where
that proof is absent. Compiler nullability diagnostics remain unsuppressed.

A recursive pattern can copy a complete struct even when direct getters
access a borrowed `ref readonly` value or a field without that copy.
Where this matters, inspect the actual Release IL for the selected target.
Keep the direct checks when a verified pattern introduces extra copies;
explain the measured compiler consequence in a local WHY and scope any
necessary IDE inspection guard to that exact check. Do not impose a timing
threshold or suppress the inspection globally.

A clear `switch` expression is preferred for selecting or computing
a result value. Its arms cover the relevant cases and handle
unknown, invalid, or null values according to the contract.
A blanket `default` must not conceal missing case handling.
The order of overlapping arms and guards is part of the domain meaning.

This preference applies to switch expressions, not to a general replacement
of `if`/`else` with switch statements. Two simple alternatives, validation,
early returns, and different predicates normally retain clear `if` guards.
A switch statement is appropriate when grouping several actions by the same
state or discriminator gives a concrete readability benefit. Extra case scopes,
`break` statements, or unrelated no-op cases alone do not provide that benefit.
An IDE suggestion is not sufficient justification for conversion. Do not create
helper methods, closures, or intermediate results solely to force a switch
expression. Neither switch form has an assumed performance advantage; preserve
evaluation order, types, ownership, and storage and verify relevant generated
code when resource behavior is uncertain.

Nested ternary chains selecting among multiple alternatives are replaced
by a clear `switch` expression where equivalent. Ordinary binary choices
remain appropriate. Conversion preserves intermediate and result types,
overload binding, null lifting, and the exact primitive type of boxed
numbers. An `object` result alone is not proof that numeric inference
preserves each arm's original type; explicit per-arm conversions are kept
where required. Stateful guards remain ordered and lazy. Predicates are
not eagerly evaluated in a tuple or duplicated solely to flatten a chain.

Enum switches account for relevant declared values, undefined numeric
values, and flag combinations according to the actual contract. Values
such as `Unspecified` or `Both` are handled deliberately when they exist.
Rejection, no-op behavior, and valid fallback behavior remain explicit.
A deliberately restricted expression-node whitelist may retain its
justified rejecting fallback with a WHY; it does not justify suppressing
missing enum handling elsewhere.

The chosen expression form preserves the required evaluation order,
number of relevant evaluations, and side effects. Property access,
deconstruction calls, and guards are not assumed to be free or
side-effect-free. Null patterns are preferred for an actual null check;
deliberately overloaded equality semantics are not replaced by different
behavior without verification.

Pattern-matching expressions and `switch` expressions are not allowed
in expression trees. A verified, translatable expression form remains
authoritative for relational queries. These boundaries are not bypassed
by unsolicited materialization or by moving filtering and projection
into application memory.

List/slice patterns and other patterns are assessed against the actual
source type for copies, materialization, boxing, and access costs.
Long sequences, multiple side effects, or required control flow
retain an appropriate `if` or `switch` statement form. No additional
closures or helper objects are introduced solely to force an expression.
Rider layout, why comments, and the verified combination of language
and target platform remain authoritative.

Prefer `All(predicate)` to an equivalent negated `Any(predicate)`. Negate the
predicate exactly and preserve null handling, short-circuit evaluation, and
qualified query translation. This makes the universal condition explicit
without relying on a leading `!`. An IDE suggestion alone is not an equivalence
proof or permission to move a database predicate into application memory.

## Spans and Loops

- `ReadOnlySpan<T>` and `Span<T>` are used wherever they make sense for
  processing contiguous data, particularly for synchronous parsers,
  scanners, comparisons, and slices without intermediate copies.
  Read-only processing preferably uses `ReadOnlySpan<T>`.
  Ownership, lifetime, and access rights of the underlying memory
  remain explicitly preserved. When retention is required or processing
  crosses an asynchronous suspension, an appropriate representation
  that preserves ownership and lifetime safety is used.
- For suitably indexable collections other than arrays and spans,
  `for` is preferred over `foreach`. The actual source type, index
  access, ordering, and required mutation/version checks still matter.
  A length or count is captured beforehand only when it may remain
  stable for the processing in question.
- `foreach` is permitted directly over arrays and spans. A required
  index, multiple regions traversed together, or another concrete
  processing reason can still justify `for` there.
- Appropriate enumeration remains in place for sources that are not
  suitably indexable, iterators, and synchronous or asynchronous sources.
  There is no materialization or repeated `ElementAt` access solely
  to force `for` or spans. Avoidable copies, unnecessary repeated
  enumeration, and worse algorithmic costs conflict with resource goals.
- Existing database/`IQueryable` composition remains verified for
  server-side execution. The local loop preference does not move
  filtering or projection into application memory without instruction.
- The preference is a mandatory design and review criterion.
  It does not imply a blanket claim that every `for` loop is faster
  or every `foreach` allocates. Concrete performance claims require
  appropriate diagnostic evidence; automatic gates that depend on
  hardware or system load remain excluded.

### Collection Expressions and Slice Storage

Expression trees retain their required execution modes. Where interpretation
is required, do not introduce ref-struct/span conversions through overload
resolution. Bind the intended non-span overload explicitly, for example
`Enumerable.SequenceEqual` for an array comparer, and verify the actual
configured expression with interpretation as well as emitted code. Static
invocation is appropriate when extension-call syntax would select a different
overload; the span and extension preferences do not override this contract.

Initialized `Span<T>` and `ReadOnlySpan<T>` values use collection expressions
when concrete storage, lifetime, initialization, copying, and allocation
behavior remain appropriate. The compiler may use inline or stack storage;
the absence of `stackalloc` syntax alone does not prove a heap allocation.
Relevant generated IL and async-state retention are checked before making
copy or allocation claims. Deliberately uninitialized or runtime-sized
`stackalloc` scratch buffers retain their appropriate explicit form.

Range syntax such as `text[..12]` is preferred for a clear equivalent slice.
The upper bound is exclusive; converting a start/count API preserves bound
calculation, evaluation count, and the required error contract. A string
slice produces a string result and may copy/allocate, whereas a span or
memory slice is a view subject to its owner's lifetime. The expression
form is chosen for the required result contract without an extra copy or
materialization solely to obtain a preferred syntax.

### Loops Instead of Tail Recursion

Prefer an equivalent, clear loop for tail-recursive processing. A tail call is
the method's final processing step; the iterative version carries its state
explicitly instead of growing the call stack with input-dependent depth.
The Rider/ReSharper tail-recursion inspection is a review trigger, not a proof
that its quick fix preserves the contract.

Preserve termination, results, evaluation order, side effects, cancellation,
and exception behavior. Compute new arguments from the correct previous state.
Check resource lifetime and release ordering around `try`/`finally`, `using`,
locks, and asynchronous work. A justified exception explains the technical or
domain reason and bounded recursion depth. Other recursive algorithms retain
the representation appropriate to their data structure and resource contract.
Performance claims require diagnostic evidence, not a timing gate.

The rule's November 8, 2026 source basis is the
[JetBrains tail-recursion inspection](https://www.jetbrains.com/help/resharper/TailRecursiveCall.html)
and the [.NET stack-overflow contract](https://learn.microsoft.com/en-us/dotnet/api/system.stackoverflowexception?view=net-10.0).

### Memory and Buffer Lifetime

`Memory<T>` and `ReadOnlyMemory<T>` complement the span rules when
a buffer view must be stored or used across `await`/`yield` boundaries.
The appropriate span view is consumed in the synchronous processing
step where possible. The respective read-only form is preferred
for read-only access.

The views describe memory regions. Passing them alone copies no
elements and transfers no memory ownership. Lifetime, permitted
retention, and owners remain part of the contract. For memory borrowed
by an asynchronous operation, the buffer must remain valid until
that operation has fully completed. Pooled buffers must not be returned
while access remains permitted, and their owners must not be disposed
prematurely.

Read-only describes this view's access rights; other access may
still modify the underlying buffer. The view is therefore neither
an immutable snapshot nor proof of safe concurrent access.
A small, long-lived slice may retain a much larger backing buffer.
Retention and any deliberately required owned copy are therefore
assessed against the ownership and lifetime contract.

This style rule alone introduces no precautionary materialization,
general pooling requirement, or new public memory-ownership API.
Existing output and lifetime contracts remain intact.

## Extension Methods and Extension Blocks

Extension methods are deliberately preferred when they make a function
on the appropriate receiver type more readable, discoverable, and
composable. Their implementation belongs to the responsible slice
or shared contract. A repository-wide collection of unrelated
extensions does not replace this assignment.

The modern `extension(...)` block syntax introduced in C# 14 is
preferred for appropriate related extensions, provided that the agreed
compiler, language, target-platform, and consumer compatibility and
the required IDE, API, and documentation tools have been verified.
The classic `this` syntax remains available for corresponding
compatibility requirements. A syntax choice alone changes neither
an agreed target platform nor existing API contracts.

Extension methods are statically bound; the syntax requires neither
its own runtime dispatcher nor a receiver wrapper object. This does
not promise inlining, identical assembly metadata, or cost-free method
contents. Unnecessary closures, delegates, boxing, value-type copies,
intermediate collections, and repeated enumeration are still avoided.
Receiver and parameter forms preserve required typing, span/memory
lifetimes, and native query composition. The chosen extension or API
form must not introduce noticeable additional overhead compared with
a direct implementation with equivalent domain behavior. Runtime,
allocations, and retained memory are assessed; necessary costs of
the domain function remain separate. Concrete claims are verified
diagnostically.

Extensions implement their assigned function or delegate to the
responsible shared implementation. They introduce neither additional
domain semantics nor a parallel search or mutation core.
Public extensions have an actual consumer and a clearly bounded
receiver/namespace scope. An extension property does not hide a
database query, IO, or mutation behind the appearance of a simple
property access; such operations remain recognizable as methods
with an explicit contract.

The XML documentation requirement also applies to extension blocks
and their members. Receivers and block-level type parameters are
documented on the block; member-specific parameters on the member.
Generated documentation, references, and the actual IDE display are
checked with the tools in use. Successful compilation alone proves
neither completeness nor correct display.

## CSharp Ground Rules and Dependencies

Nullable reference types are enabled project-wide. Nullability and
other correctness diagnostics are fixed at their cause rather than
concealed through `#pragma`, `NoWarn`, or equivalent suppressions.
The explicitly agreed local Rider/ReSharper comments for justified style
decisions and individually verified diagnostic false positives remain their
narrowly bounded exception. Actual correctness, nullability, and security
defects are repaired rather than hidden.

Locals and local-function or callback parameters do not hide surrounding local
variables or parameters. Prefer a name that describes the actual domain value
or role, such as `nativeMapping`. If no more meaningful distinction is available,
use an `inner` prefix, such as `innerMapping`, rather than retaining an ambiguous
name. A rename preserves symbol bindings and updates affected named arguments
and XML parameter documentation.

A nullable warning suppression expression (`!`) is removed only when the actual
compiler null-state and applicable API contract make it redundant. Enabling
nullable reference types alone is not sufficient evidence. A null-forgiving
operator is not a runtime null check. Required runtime guards remain intact;
verified framework initialization invariants or deliberately invalid test inputs
may still require a narrowly justified suppression. Genuine missing guarantees
are repaired at the responsible guard, annotation, or contract boundary.

Removing `!` preserves overload resolution, generic inference, expression-tree
behavior, and evaluation order. Each expression is checked individually; one
redundant suppression does not make other suppressions on the same line redundant.
These diagnostics are not hidden through blanket IDE or compiler suppressions.

Global imports are maintained in central project-specific import files.
New third-party dependencies require the user's explicit approval.
The standard library and existing framework capabilities are preferred;
a preferred expression form alone does not justify a new library
dependency.

Collection expressions (`[]`, `[first, second]`, `[.. source]`) are preferred
for suitable collection construction. When target typing requires an explicit
variable type, that type is written on the declaration rather than retaining
`var` and an older initializer syntax solely for implicit typing. This specific
preference takes precedence over the general preference for `var`.

The chosen form preserves the required collection type, mutability, ownership,
evaluation order, overload binding, and resource behavior. Spread elements
are not assumed to be free. No extra enumeration, materialization, copying,
or allocation is introduced solely to obtain collection-expression syntax.
Explicit construction remains appropriate when required capacity, comparers,
or other meaningful construction options cannot be expressed equivalently.

Fluent materialization remains explicit: prefer `source.Select(...).ToArray()`
or `.ToList()` over replacing that chain with `[.. source.Select(...)]`.
This preference does not disable collection expressions for suitable array,
list, or span construction. Roslyn IDE0305 is disabled for this purpose;
an independently reported JetBrains style suggestion does not override it.

Ordinary classes and structs use explicit constructors. This also
applies to tests, samples, benchmarks, and internal helper types.
Positional records remain permitted for appropriate data contracts.
A conversion preserves parameters, visibility, base constructors,
capture mutability, and initialization order; it does not change
host roles deliberately bound through fields or reflection.

Compiler and API checks use the existing SDK analyzers and explicitly
approved API analyzers. EditorConfig/Rider and review enforce the
constructor style rule. No additional compiler-error rule is claimed
without an analyzer approved for it; a custom file-parsing loop in
the build does not replace a compiler analyzer.

Auto-properties and fields are chosen case by case based on contract,
encapsulation, mutability, binding, and lifetime. There is neither a
blanket preference for every case nor a blanket prohibition in
`.editorconfig`. Automatic conversion of fields to auto-properties
is disabled in the Rider cleanup profile `Built-in: Custom`;
a deliberate decision for the specific type remains possible.
Automatic setter removal (`CSMakeAutoPropertyGetOnly`) is also disabled:
the type's contract determines whether a property remains mutable.

### Readonly Receivers and Defensive Struct Copies

Readonly fields, structs, parameters, and members are retained where they
express the real mutation contract. Calling a non-readonly struct member
through a readonly receiver may introduce a defensive copy. Generic
constrained interface calls are checked at that generic boundary; a
readonly concrete type alone does not prove that its generic receiver is
copy-free. A change is based on the actual readers and callers, preserving
value mutation, reference-owned side effects, ownership, and concurrency.
Readonly is not removed globally, and `Pure` is not asserted for methods
with observable effects. Important copy-elimination claims are verified in
actual before/after Release IL with appropriate behavior tests; IL changes
alone are not evidence of a native speedup.

## Async and Cancellation

Database IO consistently uses the appropriate native asynchronous APIs.
Asynchronous operations are not consumed through `.Result`, `.Wait()`,
or equivalent blocking bridges. `Task.Run` is not used merely to make
IO or synchronous library code appear asynchronous. Synchronous domain
computation remains recognizable as such.

A `CancellationToken` is propagated through execution layers to the
cancelable work. Longer-running computations observe cancellation
requests at appropriate points. Operation construction, execution start,
and effective budgets retain their existing boundaries.
Cancellation is converted neither into success nor into an ordinary
empty result.

Owned asynchronous work methods receive a required `CancellationToken`,
including internal helpers, local functions, and owned asynchronous
callback contracts. The token is the last regular parameter and has
no default value. It reaches the actual work; an unused parameter or
substituting `CancellationToken.None` does not satisfy this contract.
Callers that deliberately do not support cancellation explicitly
choose `None` at the responsible entry point.

An explicitly empty cancellation token is written as
`CancellationToken.None`, not `default`, `default(CancellationToken)`, or
`new CancellationToken()`, wherever that expression is permitted. This
also applies to synchronous support inspection, callback adapters, local
initialization, and test expectations. It expresses the existing empty
token; it does not replace an available operation token or make forward
work uninterruptible. Framework-required constant parameter defaults retain
their required syntax and do not justify optional tokens in owned APIs.

Ordinary `CancellationToken` parameters and local variables are named
`cancellationToken`, not `token` or `ct`. Where multiple tokens have distinct
roles or overlapping scopes, retain that distinction with explicit names such
as `operationCancellationToken`, `callbackCancellationToken`, or
`cleanupCancellationToken`. The same rule applies to owned callback parameters,
named arguments, XML parameter documentation, and embedded compilation examples.
Framework-owned member names remain authoritative. Naming changes do not alter
which token is propagated or introduce cancellation into protected cleanup.

Necessary, deliberately uninterruptible cleanup receives no token.
This includes disposal, rollback, and safely completing already-started
work and its resource handoff. Native APIs explicitly receive
`CancellationToken.None` there when necessary. The reason for a
non-obvious protected phase is explained at the responsible component;
a method name alone does not justify a cleanup exception.
Ordinary forward work remains cancelable.

After acquiring a resource, cancellation must not skip its safe
acceptance or disposal on rejection. Already-started work is fully
observed before leaving its ownership scope; cancelable waiting must
not leave it orphaned. Original work errors and additional cleanup
errors retain their documented priority.

Framework-defined signatures remain valid. If a call such as
`IAsyncEnumerator.MoveNextAsync()` cannot accept a parameter, its work
uses the token explicitly received at the corresponding entry point.
This is not a general exception for owned helpers or delegates.
Cleanup remains safe to execute even when a request is already canceled.

Cancellation, cleanup, and rollback must fit together. Necessary
disposal or recovery work is not prevented solely by the request token
already being canceled; its verified boundaries remain mandatory.
The reported rollback state matches the known final state.
Host callback context requirements are deliberately respected;
no independent outer commit or retry authority is introduced.

### Async Enumeration and Stored Operation Tokens

Cancelable `await foreach` consumers explicitly use
`WithCancellation(iterationCancellationToken)` before `ConfigureAwait(false)` where
applicable. The token is the actual operation or independent read-demand
token, not an arbitrary token in scope. Required factory arguments remain
present. Actual forwarding through wrappers and custom enumerators is
reviewed: `WithCancellation` passes a token to `GetAsyncEnumerator`; the
producer must honor it. Owned compiler-generated async iterators use
`[EnumeratorCancellation]` on the corresponding token parameter.

For compiler-generated iterators, the same factory and enumeration token
avoids an additional linked cancellation source. Different nondefault
tokens may require one; its allocation and disposal are considered.
The wrapper itself neither forces cancellation checks nor materializes
or enumerates the source an additional time. Custom enumeration patterns
retain a verified token contract instead of acquiring an unnecessary
adapter solely for syntax.

Deliberately uninterruptible cleanup remains protected, including
`IAsyncEnumerator.DisposeAsync()` and draining already-started work.
Where cleanup must enumerate through an API requiring a token, its
explicit `None` remains authoritative. A canceled request token is not
introduced into that phase merely to satisfy an IDE suggestion.

A parameterless checkpoint may already check a stored operation token.
Before selecting an overload or suppressing `MethodSupportsCancellation`,
verify that contract and whether the overload checks an additional token.
A confirmed redundant-token hint may receive a local WHY and matching
Rider guard. A genuinely missing or independent demand token is propagated;
a duplicate check is not added solely to silence the IDE.

## Concurrency and Shared State

Permitted concurrent use is part of the documented contract for
affected types and APIs. Immutable descriptions and mutable execution
state remain distinguishable. Work and search state have a clear
owner or synchronization verified for their shared use.

No overlapping operations are executed on the same `DbContext`.
Parallelization requires demonstrable benefit and an appropriate host,
database, and resource contract. This implies neither precautionary
global locks nor automatic internal parallelization.
Database concurrency and local thread safety are verified separately.
Ownership, validity, and disposal of metadata, descriptors, and caches
are defined according to model, host, and operation lifetimes.
Long-lived descriptions do not accidentally retain short-lived contexts,
host objects, or request values.

### Dedicated Synchronous Locks

Where the agreed language/runtime baseline supports it, dedicated
synchronous mutual exclusion uses `System.Threading.Lock`, for example
`private readonly Lock _gate = new();` with the central `System.Threading`
import. The lock expression retains that exact static type so C# uses
`EnterScope()`. Casting it to `object`, exposing an object-typed alias, or
mixing its lock with a monitor does not coordinate the same mechanism.

Migration checks every use of the gate, including `Monitor.Wait`/`Pulse`,
manual monitor operations, aliases, reentrancy, ownership, and lock ordering.
Existing monitor protocols are not replaced by a field-type edit alone.
Critical sections stay short and do not contain `await` or hold a
thread-owned lock across asynchronous suspension. Appropriate atomics,
async gates, and other synchronization contracts remain appropriate;
this preference does not introduce locks where none are needed.

### Callback and Resource Lifetimes

A callback's actual consumer determines how long captured resources must
remain valid. Synchronous invocation, fully awaited work, stored delegates,
deferred enumeration, and registered events are distinguished. All work
that may use borrowed state completes or is safely joined on every exit
before its owner is disposed, including failure and cancellation. Merely
reading a capture before the first `await` does not prove safety when the
borrowed state is passed into unjoined pending work. Unsubscription alone
is not assumed to wait for an already executing event handler.

## Comparison Rules and Culture-Independent Formats

Comparison, equality, case sensitivity, and formatting are chosen
explicitly according to their meaning. Internal technical tokens and
serialized formats do not accidentally depend on `CurrentCulture`
or machine configuration. Appropriate ordinal rules are used for
symbolic, culture-independent string comparisons; formatting of
persisted numbers and time values follows their specified
culture-independent format.

For mapped host keys and values, the verified converter, equality,
ordering, and native collation rules remain authoritative.
They are not replaced wholesale by `Ordinal` or independent
normalization. Identity, deduplication, sorting, and database
enforcement use the same declared value contract.

## Error Handling and Resource Cleanup

Exceptions are handled where known error mapping, meaningful recovery,
or necessary cleanup takes place. Native original errors and
cancellation retain their identity and stack according to the
documented error contract. Cleanup errors must not conceal the
original error. Ordinary domain result states are not recreated
as exception-based control flow.

At an explicitly justified catch-all boundary that needs no exception
object, the untyped `catch` form is preferred. Examples include isolating
diagnostic failures so they cannot replace an original execution or cleanup
failure. Deliberately swallowing a failure has a precise WHY. Narrow catches,
filters, exception identity, and rethrow behavior remain intact elsewhere.
This does not authorize blanket catch-all handling. General `catch` also
covers non-Exception thrown objects where runtime compatibility permits
them; `catch (Exception)` is not universally identical, and neither form
promises recovery from process-terminating failures.

Owned readers, commands, buffers, and other resources are released at
their verified lifetime boundary through `using`, `await using`, or
appropriate `finally` cleanup, including on error and cancellation.
Borrowed host resources are not disposed without instruction.
A closed reader, completion of a call, and the end of a host transaction
remain distinct boundaries. Work data or protection scopes that are
still required are not released prematurely.

## API Documentation and Why Comments

- All public APIs receive documentation. For C#, this means XML
  documentation on every public type and member.
  Graph's explicitly agreed framework-test entry exception is recorded in
  the [application record](engineering-standards-application.md#test-platform-and-resource-policy):
  descriptive Fact/Theory names document those entry methods, while meaningful
  class/helper XML and all public shipping-API documentation remain required.
- Internal and private APIs also receive XML documentation when it helps
  IDE users understand the contract, parameters, result, ownership,
  invariants, or side effects.
- Documentation explains the relevant contract; it does not merely
  repeat a member's name. It is maintained when behavior changes.
- Every non-obvious decision to use a particular implementation approach
  receives an explanatory why comment directly at the relevant code.
  A short `// WHY:` comment identifies, for example, the invariant,
  provider-specific behavior, or performance tradeoff.
  Obvious statements need no comments that narrate them.
- Why comments are updated when changes are made; obsolete explanations
  do not remain in code as historical justifications.
- Deliberately chosen loops and processing forms are protected locally
  against a corresponding IDE refactoring suggestion through an accurate
  why comment and the appropriate Rider/ReSharper comment, for example
  `// ReSharper disable once ForCanBeConvertedToForeach` or
  `// ReSharper disable once LoopCanBeConvertedToQuery`.
  The comment explains the specific processing and claims no unverified
  allocation or measurement. This is the explicitly requested local
  exception for these style suggestions; it does not suppress
  correctness, nullability, or security diagnostics.
  It does not imply globally disabling analysis.
- Deliberate repeated enumeration is checked before suppression.
  If the specific source is demonstrably repeatable and processing it
  again is meaningful, `PossibleMultipleEnumeration` may be suppressed
  locally through `// ReSharper disable once PossibleMultipleEnumeration`.
  A directly associated `// WHY:` comment identifies the repeatable
  source and the reason for processing it again. Materialization is
  not performed solely to remove the warning; additional memory,
  runtime, and lifetime costs are considered. Unknown, single-pass,
  or side-effecting sources do not fall within this exception.
  It permits neither globally disabling the analysis nor concealing
  an actual enumeration defect.

### Verified IDE False Positives

`AccessToDisposedClosure` is reviewed against the actual callback consumer
and complete resource-use lifetime. Only an individually confirmed false
positive receives a directly associated WHY and a local
`// ReSharper disable once AccessToDisposedClosure` at the affected reference.
In the verified Rider behavior, `disable once` covers one diagnostic;
multiple captures in an expression are checked and guarded individually.
An outer block or file-wide suppression must not conceal genuine hazards.
Intentional disposed-access tests, mixed expressions with unsafe captures,
and unproven event or pending-work lifetimes remain visible. An async method
name, a resource read before `await`, or eventual event unsubscription alone
is insufficient lifetime evidence. The same discipline applies to any
other approved local false-positive exception.

## Formatting and Blank Lines

The existing `.editorconfig` and customary Rider formatting serve
as the formatting reference. Formatting and cleanup use the current
Rider CLI and current `Built-in: Custom` profile. C# lines are at
most 120 characters long. `dotnet format whitespace` is not run
because its layout differs from the desired Rider formatting.

Project-defined cleanup profiles are versioned in the solution's team-shared
settings layer. Their effective options must be reproducible without a
maintainer's personal settings. The content reference is the maintainer's
current global `Built-in: Custom` profile for the installed Rider version,
not an unchecked copy from another repository. Compare every adoption or
change against that original and explain deliberate differences. The
repository's Markdown exclusion and explicit setter-preservation option
remain mandatory even when the global format stores a default implicitly.
Cleanup is still followed by diff and build verification; a saved profile
does not prove a behavior-preserving result.

Inspection groups are first checked against this catalog rather than
automatically classified as optional style. Implement each applicable change
or retain it with the permitted local rationale and suppression; inspect
equivalent source sites even when the IDE does not report them.

### Individual Inspection Groups

- `InvertIf` is not a finding. Apply it only for a concrete readability benefit;
  otherwise retain the existing form without an explanatory comment.
- `UseCollectionExpression` follows the collection rules. Suitable construction
  and arguments use collection expressions, with an explicit target type when
  necessary. Fluent `.ToArray()`/`.ToList()` materialization is not rewritten to
  a spread. Such reported sites retain a concrete WHY and a local
  `// ReSharper disable once UseCollectionExpression` comment.
- `ConvertToExtensionBlock` follows the qualified C# 14 extension-block rule.
  It does not concern constructors; primary constructors remain excluded.
- `MethodHasAsyncOverload` uses the asynchronous overload and actual token in
  asynchronous work. A test of the synchronous contract or a real technical
  exception retains a WHY and the matching local Rider comment.
- `ConvertIfStatementToReturnStatement` is applied for a short, readable binary
  conditional. Keep `if` without a comment when conversion would produce nested
  conditionals or a hard-to-read expression.
- `IDE0055` is not a finding by itself. Rider remains the layout reference;
  the separate explicit blank-line rules below are still checked.
- Actually dead internal code is removed. Reflection-bound and expression-tree
  fixtures are not classified as dead solely from direct-call analysis.
- Public API remains governed by PublicApiAnalyzers and its shipped/unshipped
  baselines. Public types additionally use Rider `[PublicAPI]`; actual implicit
  reflection consumers use `[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]`.
  The annotation reference is build-only with `PrivateAssets="all"`; conditional
  annotation emission stays disabled and no annotation assembly or dependency
  enters shipping artifacts. Shared linked helpers use a justified file-scoped
  inspection treatment instead. Introducing the package still requires the
  project's explicit dependency approval and actual artifact verification.

Automatic cleanup excludes Markdown documents. Prose, code notation and
mathematical expressions are reviewed explicitly; a formatter must not silently
rewrite their meaning. Repository profiles disable Markdown reformatting, and
CLI cleanup invocations exclude Markdown files.

Short operators with one clear result expression prefer expression bodies.
The agreed settings are `csharp_style_expression_bodied_operators = true:suggestion`
and `resharper_csharp_wrap_before_arrow_with_expressions = true`.
A block remains appropriate for meaningful multi-step behavior. Ordinary
ternary layout follows the existing Rider/EditorConfig style; global layout
is not changed solely to place `? [` or `: [` together.

Equivalent range and from-end index expressions are preferred through
`csharp_style_prefer_range_operator = true:suggestion` and
`csharp_style_prefer_index_operator = true:suggestion`. Conversions preserve the
receiver's actual type, evaluation order, bounds behavior and resource contract.

When a declaration uses an expression body, its expression starts on the same
line as `=>`. If the 120-character limit requires a break, prefer placing the
arrow on the next line with its expression rather than separating them.
Methods, properties and accessors use the `always` expression-body placement
setting; existing expression-member arrangement is not preserved.
Collection expressions are the explicit exception: their opening bracket may
start on the next line so Allman layout remains consistent for expressions.
Object initializers, switch-expression braces and block-lambda braces retain
their existing layout. Comments remain attached to their responsible member or
operation; raw-string values are preserved.

Multiline SQL and SQL-fragment composition prefer readable interpolated raw
strings over long concatenation chains when equivalent. Runtime SQL text,
parameter placeholders, parameter types/values, provider-delimited identifiers,
and `string` versus `FormattableString` overload selection are preserved.
Interpolation is limited to qualified identifiers or deliberately trusted
SQL fragments; application values remain correctly parameterized. Dollar and
brace counts preserve literal placeholders such as `{0}` where required.
The agreed indentation setting is `resharper_csharp_indent_raw_literal_string = indent`.
A formatting or cleanup change is checked against actual string/SQL values;
valid C# syntax alone does not prove that indentation or line breaks preserved
the runtime text. Intentional SQL-text changes receive their own review.

The following explicit blank-line rules also apply:

1. A completed `if`, `else`, or `switch` block is followed by a blank
   line before the next statement. Related branches of an `if`/`else`
   construction remain together.
2. A variable initialization spanning more than one line is followed
   by a blank line.
3. A blank line precedes `return`. The exception applies when the block
   containing that `return` consists of only two code lines.
4. Blank lines separate logical groups for readability.
5. In tests, blank lines clearly separate the Arrange, Act, and Assert
   phases.

Running a formatter does not replace checking these rules.

New and modified repository content uses ASCII characters unless an
exception has been explicitly agreed. File-type-specific rules for
encoding, line endings, and final newline follow the project
configuration; ADRs explicitly require ASCII, LF, and a final newline.

## Tests and Arrange Act Assert

Where meaningful, promised behavior is covered by positive and negative
tests. This includes relevant boundary cases, error paths, and
regressions. Evidence must fit the contract being checked;
a compiling API sample alone proves neither correct runtime behavior
nor working database integration.

Test frameworks and their versions form an explicitly approved project
baseline. For example, an approved xUnit v3 baseline remains binding for
its project; it does not implicitly select the framework, runtime, or
database versions for every other project.

Database integration tests use containerized databases through
Testcontainers. A server or engine may be shared; each test case
receives its own isolated data and state scope. This isolation permits
parallel test cases without interference. Shared infrastructure does
not replace case isolation; connections, contexts, transactions,
and resources continue to follow their ownership and lifetime contract.

Independent test cases and engine suites run in parallel by default where
their ownership, resource, and consistency contracts permit it. Sharing
a server does not serialize all cases. Necessary serialization has a
concrete documented reason and stays limited to the affected responsibility.

Each test checks one coherent, independently observable behavior and
has exactly one meaningful Arrange/Act/Assert sequence in this order.
The markers structure actual phases and are not inserted merely
to satisfy the form:

1. `// Arrange`: establish the complete required initial state.
2. `// Act`: execute the behavior; capture an expected exception here.
3. `// Assert`: check the result, error details, and relevant final state.

The phases are separated by blank lines. A repeated Arrange/Act/Assert
sequence or another independent action after assertions is split
into separate tests. Multiple assertions about the same result
are meaningful and do not constitute another Act phase.

A coherent rollback, retry, or concurrency scenario may contain several
necessary steps within a single Act phase when their relationship
is precisely the contract being checked. This does not create
interdependent tests. Independent input variants are represented
as separate tests or individually recognizable parameterized cases.

## README and Further Documentation

The README and further documentation are understandable and task-focused:

- The README explains purpose, getting started, and first use.
- Further guides explain supported behavior, concrete examples,
  and relevant error boundaries.
- Each contract has one authoritative documentation location.
  Other documents link to it instead of maintaining the same contract
  twice.
- API documentation, guides, and tests are kept current together
  when corresponding behavior changes.

Samples have a runnable `Program.cs` entry point and are actually
executed during verification. They demonstrate the promised behavior
and check relevant results. A compile-only probe does not replace
this runtime evidence.

Repository content contains no authorship attribution to development
assistants or model names. Domain-responsible people, decision authority,
and actual evidence remain clear.

External references may make the documentation style more concrete.
Their use establishes neither a shared codebase nor a new dependency
or automatic adoption of tools.

## Decision Documentation with MADR 4.0

All decisions relevant to the project are permanently documented in
the project repository under `docs/decisions/` as Architecture Decision
Records. MADR 4.0.0 and the complete format and content contract of
Doka MADR Enterprise Profile 1.0 are mandatory. The profile name and
`doka-profile-version` identify the shared document format;
they do not establish product affiliation. The additional metadata,
status rules, and required sections are extensions of the Doka profile;
they are not presented as requirements of unmodified MADR.

Relevant decisions include architecture and responsibilities, public API
and behavior contracts, mapping and storage layout, provider differences,
transactions and consistency, and algorithms, optimizations, and their
prerequisites. Deliberately accepted limitations and tradeoffs involving
maintainability, performance, and memory use also belong here.
Each record addresses a clearly bounded decision question.
Related agreements may form one record when their individual statements
and origins remain traceable.

Product documentation describes decisions, responsible people, and
evidence without authorship attribution to a development assistant
or model. Ineffective acceptances and their revocations remain visible
as actual history; implementation approvals do not become decision
approvals.

### Format and Required Content

- Files use `D-NNN-lowercase-version-safe-slug.md`; the slug contains
  only ASCII lowercase letters, digits, hyphens, and version periods.
  The filename, metadata ID, and H1
  `# D-NNN -- Short decision title` agree.
  IDs start at `D-001`, are unique and gapless, and are not reassigned
  or renumbered after entering the merged repository history.
  The corpus has a linked `README.md` as its index, a `MADR-PROFILE.md`,
  and a complete `adr-template.md`.
- Every record begins with the thirteen flat YAML keys in this order:
  `id`, `status`, `date`, `decision-makers`, `consulted`, `informed`,
  `scope`, `supersedes`, `superseded-by`, `amends`, `amended-by`,
  `madr-version`, `doka-profile-version`.
  The version values are `"4.0.0"` and `"1.0"`. Additional or nested
  metadata is not introduced. The title appears in the H1.
- `decision-makers` names the actual responsible people for the
  respective project. `consulted` names participants actually consulted
  and remains empty without an actual designation.
  `informed` is always exactly `["@doka-labs/core-maintainers"]` and
  identifies the mandatory audience. Entries prove neither approval
  nor that notification has occurred.
- Records use ASCII, LF, and a final newline.
  Every heading is preceded by a blank line.

The placeholders in the following structural example are replaced
with actual values when writing a record:

```yaml
---
id: D-NNN
status: proposed
date: YYYY-MM-DD
decision-makers: ["Full name"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Clearly bounded decision question"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---
```

Each field occurs exactly once. ID, status, date, scope, and profile
versions are nonempty scalar values. Participant and relationship
fields are single-line lists of unique entries. `decision-makers`
is not empty; `consulted` and the relationship lists may be empty.
`informed` is exactly `["@doka-labs/core-maintainers"]` and must not
be empty. Relationships contain only ADR IDs.
`date` uses a valid calendar date in `YYYY-MM-DD` form and identifies the
latest actual decision update, matching the last `Decision History` entry.
The original recording date belongs to the first history entry.

Frontmatter is the only current metadata source. Status, date, and
scope are not repeated in the body as a labeled metadata block.
An additional `original record metadata` migration block is prohibited.
Historical changes belong in Decision History; implementation details
belong in More Information or Implementation References.

The complete section hierarchy is mandatory. Every fixed section
occurs exactly once at the shown level and in this order; headings
inside example code blocks do not count as sections of the record:

```text
## Context and Problem Statement
## Decision Drivers
## Considered Options
## Decision Outcome
### Consequences
### Confirmation
## Pros and Cons of the Options
### Exact first considered option
### Exact second considered option
## More Information
### Re-evaluation Triggers
### Decision History
### Implementation References
### Sources
```

Every required section contains meaningful content. At least two
credible alternatives are evaluated with real advantages and
disadvantages for each. Every option has exactly one H3 section
with the identical name and in the same order. `Decision Outcome`
uses `Chosen option: "Exact option title", because ...`; the option
name matches an entry under `Considered Options`. Each option and
`Consequences` contain at least one `Good, because ...` entry and
one `Bad, because ...` entry. Rationales identify concrete effects
on the decision criteria.

`Confirmation` describes reproducible checks with expected results
and relevant negative or boundary cases. Listed verification steps
and evidence already obtained remain distinguishable.
For implementation dependent on a trigger, the record states in a
verifiable way whether the observable trigger has occurred.
If it has occurred, the confirmation procedure then required must
be applied and its result evidenced. If it has not occurred, that
state and the procedure required later remain clear.
Review approval alone does not confirm implementation.
This does not require a new automatic gate.

`Re-evaluation Triggers` identifies concrete conditions for renewed
assessment. `Implementation References` links to relevant repository
artifacts that actually exist; outstanding implementation and evidence
are explicitly identified.

### Status, History, and Sources

The status values have the following meanings:

| Status | Meaning |
| --- | --- |
| `proposed` | Proposal for review; not yet binding. |
| `accepted` | Accepted by the responsible people; required implementation confirmation may still be outstanding. |
| `implemented` | Accepted and confirmed through appropriate implementation evidence. |
| `rejected` | Reviewed and rejected before acceptance; was not binding. |
| `deprecated` | Still historically relevant but no longer recommended. |
| `superseded` | Replaced by at least one named successor. |

Only these status transitions are permitted:

- `proposed -> accepted`
- `proposed -> rejected`
- `accepted -> implemented`
- `accepted -> deprecated`
- `accepted -> superseded`
- `implemented -> deprecated`
- `implemented -> superseded`

Existing code, a compiler probe, or a passing test does not grant
approval. A retrospective rationale for an existing implementation
also requires evidenced acceptance.

The metadata contains the current state. `Decision History`
documents recording, evidenced acceptance, status changes, and
significant later adjustments as dated list entries:

```text
- YYYY-MM-DD: Decision recorded with status proposed.
- YYYY-MM-DD: Status changed from <old> to <new>.
- YYYY-MM-DD: Rationale, review, or another evidenced event.
```

The first entry uses the shown recording phrase and preserves the actual
recording date. The last event's date matches `date`. All dates are valid
and chronologically nondecreasing. Status transitions use the shown phrase
exactly; further rationales may receive their own dated entries.
The complete status chain is valid and ends at the current metadata status.

Later changes or profile migrations preserve the original recording entry,
append an actual dated event, and set `date` to that latest event. When a
previously agreed decision is recorded later, the actual recording date and
evidenced earlier approval remain separately identifiable.
Historical dates, approvals, and implementation states are not invented.

Actual replacements and amendments use the reciprocal relationships
`supersedes`/`superseded-by` and `amends`/`amended-by`, respectively.
All IDs resolve to existing records; self-references are prohibited.
A replacement sets the old record to `superseded` and names its
successor in `superseded-by`. Conversely, every record with status
`superseded` requires at least one such successor.

An `amends` relationship supplements a record that remains valid and
does not change its status by that relationship alone. Both sides
of a relationship and their histories are maintained together.
Content changes receive a history entry. Ordinary topical references
remain normal links and create no invented amendment or replacement.

External claims are checked against appropriate primary sources.
External URLs appear in a record exclusively under `Sources`.
Every entry uses the following structure with a title, direct source
address, primary-source designation, and actual retrieval date;
the line shows a concrete format example:

```text
- [MADR 4.0.0 full template](https://github.com/adr/madr/blob/4.0.0/template/adr-template.md) (primary source; retrieved 2026-10-28)
```

Versioned contracts use appropriately versioned sources.
The retrieval date identifies the actual verification of the claim
and is distinct from the ADR's recording date. The source and
publisher must be authoritative for the specific claim;
format compliance alone does not confirm its correctness.

Decisions internal to the repository instead use exactly:

```text
- No external sources; repository evidence only.
```

This marker is not mixed with external sources. Local implementation
and test evidence appears under Implementation References as
resolvable repository links.

### Existing Decisions and Ongoing Maintenance

Project decisions already accepted but still documented outside the
repository are transferred into this ADR corpus in full and in a
self-contained form before implementation of the affected areas.
Context, requirements, alternatives, tradeoffs, outcome, and relevant
boundaries are documented in the repository itself. This includes
the present agreement on the documentation standard.
Previously confirmed decisions remain accepted; importing reviewable
API proposals does not automatically turn them into accepted decisions.
The mapping preserves all relevant subcontracts, sources, and still-open
comparison tasks. The internal mapping to previous review materials
remains in the working files; it is not imported as a reference
into the product repository.

New relevant decisions are documented with their respective design
or change. An ADR explains the decision, alternatives, and consequences
and links to the authoritative contracts, guides, and evidence.
Their complete contents are not recreated as a second independently
maintained version. Non-obvious local implementation reasons retain
their why comment in code and link to the responsible ADR when needed.

### Self-Contained Repository Documentation and Accessible Sources

All content in the project repository must be understandable and
verifiable by repository readers without access to the private working
environment. This also applies to ADRs, standards, guides, samples,
and comments.

- Internal repository references use relative paths and resolve within
  the product repository. Relevant contracts and rationales are maintained
  there in full at their responsible documentation location.
- External primary sources are explicitly permitted. Their links must
  be accessible to repository readers independently of private working
  files, for example as a public specification, paper, official
  documentation, or public source repository. The MADR profile's
  source rules remain intact.
- References to the review folder, private planning Markdown, local
  neighboring-repository files, temporary agent artifacts, or working
  files accessible only internally are prohibited in the product
  repository. This also applies to absolute local documentation paths
  and file URLs, as well as metadata, comments, or footnotes used as
  indirect reference routes.
- During transfer, required content is incorporated into the appropriate
  repository documentation and external claims are supported by
  accessible primary sources. The required decision context must not
  remain solely in the private source file. Verification covers both
  resolvable links and self-contained content.

Internal origin mappings may remain in private working materials.
Repository documentation does not require those materials to
understand or verify its claims.

Official, independently accessible primary sources are referenced
with the specific document and relevant sections. Whether original
full texts are also included in the repository is a separate project
decision subject to the respective terms of use. Such storage is
not a prerequisite for reliable references.

The format and content standard applies independently of additional
tools. It does not commission ADR validators, generated JSON indexes,
CI/build gates, or a Python framework. Additional tools and their
integration require an appropriate, explicitly commissioned scope
of work.

## Scope of Work and Introduction Sequence

Required contracts and acceptance criteria are specified before
implementation. A pre-plan with a current-state inventory and
up-to-date comparison of external versions and capabilities sits
between specification and implementation planning.
The agreed delivery sequence is
`spec -> pre-plan -> plan -> phase -> checklist -> review -> findings -> final`.
Implementation is reconciled against the commissioned components and
their actual evidence; outstanding work remains visible.

The agreed scope is implemented in full. Scope reductions or changed
commitments are not unilaterally justified by effort, complexity,
or supposed maintainability. Genuinely open contract decisions are
presented for decision with context, meaningful options, advantages,
disadvantages, and a recommendation.

For initial implementations, CI, workflows, release, and publication
are treated as subsequent work after implementation is complete.
This does not silently revoke existing project obligations.
The quality standard alone does not commission additional validators,
gates, or a custom Python or other verification framework.

Tools, infrastructure, and external actions receive their explicit
scope of work. Documented standards, samples, compiler probes, and
functional implementation are not presented as equivalent delivery
states.

Git mutations such as staging, commits, and history changes require the
explicit authorization applicable to that action. Successful checks do
not grant commit or publication permission. Existing user changes remain
intact; a project's additional personal-review boundary remains binding.

## Evidence and Technical Sources

Claims distinguish verified observations, conclusions, assumptions,
and still-open questions. The strength of a claim matches the actual
evidence. A listed command is not yet an executed check;
successful compilation proves neither runtime correctness nor
performance.

Versioned and changing external claims are checked against appropriate
primary sources when used. What matters is whether the source supports
the specific claim. A source label or retrieval date alone does not
establish that.

The following technical sources were checked on October 28, 2026.
This date identifies a source snapshot, not a permanent commitment
to currency for future projects. Required version and capability
claims are checked again when used later. The sources provide technical
foundations; the project standards themselves contain the agreed
mandatory requirements.

- [MADR 4.0.0 full template](https://github.com/adr/madr/blob/4.0.0/template/adr-template.md)
  (primary source; retrieved 2026-10-28).
- [MADR 4.0.0 changelog](https://github.com/adr/madr/blob/4.0.0/CHANGELOG.md)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Memory and Span usage guidelines](https://learn.microsoft.com/en-us/dotnet/standard/memory-and-spans/memory-t-usage-guidelines)
  (primary source; retrieved 2026-10-28).
- [Microsoft: C# iteration statements](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/statements/iteration-statements)
  (primary source; retrieved 2026-10-28).
- [JetBrains: For-loop can be converted into foreach-loop](https://www.jetbrains.com/help/resharper/ForCanBeConvertedToForeach.html)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Memory API and asynchronous lifetime](https://learn.microsoft.com/en-us/dotnet/api/system.memory-1?view=net-10.0)
  (primary source; retrieved 2026-10-28).
- [Microsoft: ReadOnlyMemory implementation, .NET 10.0.0](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/ReadOnlyMemory.cs)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Extension members and C# 14 syntax](https://learn.microsoft.com/en-us/dotnet/csharp/programming-guide/classes-and-structs/extension-methods)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Extension feature proposal, static implementation, and XML documentation](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-14.0/extensions)
  (primary source; retrieved 2026-10-28).
- [Microsoft: C# language version configuration and target platform](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/configure-language-version)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Pattern matching](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/patterns/pattern-matching)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Pattern reference](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/patterns)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Switch expressions](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/switch-expression)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Asynchronous execution](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/async-scenarios)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Cooperative cancellation](https://learn.microsoft.com/en-us/dotnet/standard/threading/cancellation-in-managed-threads)
  (primary source; retrieved 2026-10-28).
- [Microsoft: DbContext lifetime and thread safety](https://learn.microsoft.com/en-us/ef/core/dbcontext-configuration/)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Explicit string comparisons and formats](https://learn.microsoft.com/en-us/dotnet/standard/base-types/best-practices-strings)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Exception handling and resource cleanup](https://learn.microsoft.com/en-us/dotnet/standard/exceptions/best-practices-for-exceptions)
  (primary source; retrieved 2026-10-28).
- [Microsoft: Expression tree restrictions](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-messages/expression-tree-restrictions)
  (primary source; retrieved 2026-10-28).

### Sources for the November 8, 2026 Additions

The following primary sources were checked on November 8, 2026 for the
specific additions above. They explain language and IDE behavior; they do
not establish allocation, lifetime, or performance properties for an
uninspected implementation.

- [Microsoft: Collection expressions](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/collection-expressions)
  (primary source; retrieved 2026-11-08).
- [Microsoft: Readonly struct members and defensive copies](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/struct)
  (primary source; retrieved 2026-11-08).
- [Microsoft: Async streams and enumeration cancellation](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/generate-consume-asynchronous-stream)
  (primary source; retrieved 2026-11-08).
- [Microsoft: Lock statement and exact receiver type](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/statements/lock)
  (primary source; retrieved 2026-11-08).
- [Microsoft: System.Threading.Lock, .NET 10](https://learn.microsoft.com/en-us/dotnet/api/system.threading.lock?view=net-10.0)
  (primary source; retrieved 2026-11-08).
- [Microsoft: General catch and non-CLS exceptions](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-messages/cs1058)
  (primary source; retrieved 2026-11-08).
- [Microsoft: Raw string literal values and indentation](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/strings/raw-string-literals)
  (primary source; retrieved 2026-11-08).
- [JetBrains: Capture of a disposed variable](https://www.jetbrains.com/help/rider/AccessToDisposedClosure.html)
  (primary source; retrieved 2026-11-08).
- [JetBrains: Method with cancellation-supporting overload](https://www.jetbrains.com/help/inspectopedia/MethodSupportsCancellation.html)
  (primary source; retrieved 2026-11-08).
- [JetBrains: Replace Substring with a range indexer](https://www.jetbrains.com/help/rider/ReplaceSubstringWithRangeIndexer.html)
  (primary source; retrieved 2026-11-08).
- [JetBrains: C# EditorConfig line-break properties](https://www.jetbrains.com/help/rider/EditorConfig_CSHARP_LineBreaksPageSchema.html)
  (primary source; retrieved 2026-11-08).
- [Microsoft: Explicit empty CancellationToken, .NET 10](https://learn.microsoft.com/en-us/dotnet/api/system.threading.cancellationtoken.none?view=net-10.0)
  (primary source; retrieved 2026-11-08).
- [JetBrains: Relational pattern simplification](https://www.jetbrains.com/help/resharper/RedundantIsBeforeRelationalPattern.html)
  (primary source; retrieved 2026-11-08).

### Source for the November 9, 2026 Expression-Tree Clarification

- [Microsoft: C# 14 overload resolution with span parameters](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/10.0/csharp-overload-resolution)
  (primary source; retrieved 2026-11-09).
