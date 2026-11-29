---
id: D-071
status: implemented
date: 2026-11-29
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "JetBrains inspection severity for test and benchmark code"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-071 -- Inspection severity in tests and benchmarks

## Context and Problem Statement

JetBrains code inspection reports several hint groups in test and benchmark code
whose premise does not hold there. Test graph, entity, key and converter types
are reached by model code that the tests generate and compile at run time, by EF
Core metadata and by xUnit through reflection. Test helpers take the values they
assert on, and the inspection counts xUnit assertions as precondition checks.
Files under `tests/Shared` are compiled into several test assemblies, and the
inspection misses their uses in the other assemblies. BenchmarkDotNet discovers
benchmark classes, methods and `[Params]` properties through reflection.

Acting on these hints breaks the build or the tests: making test types private
broke generated model code with CS0122, init-only setters in shared files broke
the other test assemblies that set them, every member and type reported as
unused in `tests/Shared` is in fact used by another test assembly, and private
or get-only benchmark members failed the BenchmarkDotNet analyzers (BDN1203,
BDN1206). Which severity should these groups have outside `src`?

## Decision Drivers

- Product code keeps every inspection active.
- A suppression states a true reason that holds for its whole scope.
- Real defects in test and benchmark code are still found and fixed.
- Hundreds of per-site comments must not bury the test code.

## Considered Options

- Turn off the affected inspections per directory in `.editorconfig`
- Suppress each site with a local comment
- Act on every hint

## Decision Outcome

Chosen option: "Turn off the affected inspections per directory in
`.editorconfig`", because the reason is structural for the whole directory, it
keeps the product rules unchanged and it avoids several hundred identical
comments.

The scopes are:

- `tests/.editorconfig`, all test files: `MemberCanBePrivate.Global`,
  `ClassNeverInstantiated.Global`, `ClassNeverInstantiated.Local`,
  `UnusedAutoPropertyAccessor.Global` and
  `ParameterOnlyUsedForPreconditionCheck.Global`/`.Local`.
- `tests/.editorconfig`, `Shared/**.cs`: additionally
  `PropertyCanBeMadeInitOnly.Global`, `NotAccessedPositionalProperty.Global`,
  `UnusedMember.Global` and `UnusedType.Global`.
- `benchmarks/.editorconfig`: `MemberCanBePrivate.Global`,
  `AutoPropertyCanBeMadeGetOnly.Global`, `PropertyCanBeMadeInitOnly.Global` and
  `UnusedAutoPropertyAccessor.Global`.

All other inspections stay active in test and benchmark code. Their findings
are fixed or suppressed locally with a WHY comment.

### Consequences

- Good, because product code keeps all inspections and test code stays
  readable.
- Good, because the hints that broke the build or the tests no longer invite
  that change.
- Bad, because a genuinely unused test member in these groups is no longer
  reported; reviews and the remaining inspections must catch it.

### Confirmation

- A JetBrains inspection run reports none of the listed inspections inside the
  stated scopes and still reports them in `src`.
- The full test and benchmark test runs pass with the unchanged modifiers.

## Pros and Cons of the Options

### Turn off the affected inspections per directory in `.editorconfig`

- Good, because one stated reason covers each directory.
- Bad, because it also hides real cases of these groups in that directory.

### Suppress each site with a local comment

- Good, because each site is decided on its own.
- Bad, because several hundred comments repeat the same structural reason.

### Act on every hint

- Good, because no inspection is turned off.
- Bad, because it breaks generated model code, shared test files and
  BenchmarkDotNet discovery.

## More Information

JetBrains reads inspection severities from EditorConfig properties of the form
`resharper_<inspection>_highlighting` with the values `error`, `warning`,
`suggestion`, `hint` or `none`, and honors file masks in section headers. A
JetBrains inspection run on 2026-11-29 confirmed that the `Shared/**.cs` section
applies only below `tests/Shared`.

### Re-evaluation Triggers

- Test types stop being reached by generated model code or reflection.
- `tests/Shared` stops being compiled into several assemblies.
- BenchmarkDotNet no longer requires public, settable benchmark members.

### Decision History

- 2026-11-29: Decision recorded with status proposed.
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

- [tests/.editorconfig](../../tests/.editorconfig)
- [benchmarks/.editorconfig](../../benchmarks/.editorconfig)

### Sources

- [ReSharper: configure inspection severity with EditorConfig](https://www.jetbrains.com/help/resharper/Code_Analysis__Configuring_Warnings.html) (primary source; retrieved 2026-11-29)
- [ReSharper: C# code inspection index with EditorConfig property names](https://www.jetbrains.com/help/resharper/Reference__Code_Inspections_CSHARP.html) (primary source; retrieved 2026-11-29)
