---
id: D-073
status: accepted
date: 2026-12-15
decision-makers: [Dominic Kalkbrenner]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Separation of ordinary, stress, tooling and study code in tests and CI"
supersedes: []
superseded-by: []
amends: [D-066]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-073 -- Separate qualification projects and local opt-in workloads

## Context and Problem Statement

D-066 moved large loads, implementation comparisons, studies, container
startup, benchmark Dry jobs and package inspection into xUnit `Explicit = true`
lanes. The release candidate of `10.0.0-rc.1` (run 46847668171) then failed its
qualification: xUnit reports every explicit case an ordinary run leaves out as
not run, `doka-labs/workflows` counts such a result as a failure, and the
explicit workflow selected no target, so 1,022 explicit cases had run on no
engine at all. Reading the explicit cases by what they check showed seven
different groups: a finished study whose code ships nothing, comparisons of
internal alternatives whose code ships, comparisons of public layouts,
large-graph stress cases, package inspection, container startup of the test
tooling, and benchmark Dry jobs. How are these groups kept apart so that every
case that should run does run, on every target it claims?

## Decision Drivers

- Every result in a qualification is a case that actually ran; a case left out
  must not hide in a test report.
- A group runs on every target it claims, or its restriction is visible.
- Pull requests stay as fast as the ordinary suites; slow groups run where they
  matter.
- No group enters the release candidate before it has passed on every target
  (SQL Server runs only on native x64, so CI is its first run).
- No check exists twice.

## Considered Options

- Test projects per group, selected by the workflows
- Traits on the cases and a filter in each job
- Keep explicit lanes and accept not-run results in the qualification

## Decision Outcome

Chosen option: "Test projects per group, selected by the workflows", because a
project boundary makes visible which job runs which cases, and every job runs
its projects completely, so the qualification can keep treating a not-run
result as a failure.

- The workflow selects projects. The [shared test action](../../.github/actions/run-tests/action.yml)
  passes `--explicit on` to every selected project so it runs both ordinary
  and explicit cases. No qualification accepts missing results.
- Use `Explicit` for local opt-in workloads. Mark every stress and tooling
  case and the large profile and batch cases in mixed projects. The local
  Run All command discovers these cases without executing them. Startup
  probes select their case and enable explicit execution in the child too.
- Comparisons of public layouts and of internal reference/candidate routes are
  ordinary tests in `Doka.EntityFrameworkCore.Graph.MySql.Tests` and
  `Doka.EntityFrameworkCore.Graph.Providers.Tests`. The internal routes ship in
  the packages, so the ordinary run checks them; whether a candidate becomes a
  default or an option is a separate decision.
- The 10,000- and 100,000-edge cases live in
  `Doka.EntityFrameworkCore.Graph.MySql.Stress.Tests` and
  `Doka.EntityFrameworkCore.Graph.Providers.Stress.Tests`. They assert exact
  results and no time. `.github/workflows/tests-stress.yml` runs them once per
  MySQL/MariaDB engine and PostgreSQL version; the provider cases select
  PostgreSQL only. The release candidate calls this workflow and the tooling
  workflow: the release qualification requires results of every test project
  of the repository.
- Container startup of fixtures, samples and benchmark databases and the
  BenchmarkDotNet Dry jobs live in `Doka.EntityFrameworkCore.Graph.Tooling.Tests`.
  CI runs it in every pull request that is not documentation-only and in
  every scheduled or manual run of `main`. Its cases run product code that no
  other job runs, so a change under `src/` can break them, and the required
  gate of `doka-labs/workflows` counts a skipped job as a failure outside
  documentation-only pull requests.
- Package metadata and layout are checked once, by `doka-labs/workflows` 0.7.0
  against `release.metadata` and `release.packageRules`; the repository's own
  packaging test project is removed.
- A study ends with a decision record and a result document. Its code leaves
  the tree; the record links the last commit that holds it.

### Consequences

- Good, because a not-run result in a qualification now always means a case
  that should have run and did not.
- Good, because the comparisons of shipped internal routes run in every pull
  request on every target (about one minute per portable target, measured in
  run 46847668171).
- Bad, because the tooling checks add about 23 runner minutes to every
  pull request that is not documentation-only; the pull request does not
  take longer, since the SQL Server jobs run longer in parallel (run
  47096331659).
- Bad, because a local Run All report includes unexecuted workloads.
  It cannot serve as qualification evidence.
- Bad, because the release candidate run also carries the stress and
  tooling jobs; the tooling job took 27 minutes in run 47179916343.
- Bad, because a study can only be run again from its old commit.

### Confirmation

- `dotnet build Doka.EntityFrameworkCore.Graph.slnx -c Release`: no warning,
  no error.
- The pull request CI runs the ordinary suites, now with the comparison cases,
  on every target, and the tooling job.
- `tests-stress.yml` on every target in the release candidate run: run
  48871110901 of 10.0.0-rc.2 passed on all eleven MariaDB, MySQL and
  PostgreSQL targets.
- List the stress and tooling projects with `-list full/json`. All their
  cases must report `Explicit: true`. Run each selected project with
  `--explicit on` and require executed cases in its TRX report.

## Pros and Cons of the Options

### Test projects per group, selected by the workflows

- Good, because the workflow file shows which job runs which group.
- Good, because local selection cannot change a CI project's membership.
- Bad, because stress and tooling projects link fixture sources of the
  ordinary projects.

### Traits on the cases and a filter in each job

- Good, because no case moves.
- Bad, because a case a filter leaves out appears in no report, so a group that
  never runs is as invisible as before.

### Keep explicit lanes and accept not-run results in the qualification

- Good, because nothing moves in this repository.
- Bad, because the qualification could no longer tell a case that should not
  run from one that silently did not, the failure that run 46847668171 exposed.

## More Information

xUnit v3 runs explicit tests only on request and reports the others as not
run. Microsoft names separate test projects as a way to keep test kinds apart.
GitHub leaves a required check pending when a paths filter skips its workflow,
but reports a job skipped by its condition as success; the required gate of
`doka-labs/workflows` therefore reads the result of every job itself and
accepts a skipped one only in a documentation-only pull request. Scheduled workflows run
only on the default branch, so they cannot qualify a release line.

### Re-evaluation Triggers

- A stress case targets SQLite or SQL Server.
- An internal candidate route becomes a default or a public option, or is
  removed.
- `doka-labs/workflows` accepts not-run results for a declared reason.

### Decision History

- 2026-12-02: Decision recorded with status accepted.
- 2026-12-03: The tooling job runs in every pull request that is not
  documentation-only. Its path condition skipped the job in pull request 5,
  and the required gate failed with "tooling ended with skipped."
- 2026-12-03: The release candidate calls the stress and tooling workflows.
  Release candidate run 47188829837 failed its qualification with "Test
  projects without results" for the three projects it did not run.
- 2026-12-13: Separate local opt-in execution from CI project selection.
  Run All previously started both stress assemblies and the tooling suite,
  while the default CI runner omitted explicit cases in mixed projects.
- 2026-12-15: Recorded the stress result of the release candidate run of
  10.0.0-rc.2; the decision is unchanged.

### Implementation References

- [Test groups in the test guide](../../tests/README.md#test-groups).
- [Stress workflow](../../.github/workflows/tests-stress.yml).
- [Tooling workflow](../../.github/workflows/tests-tooling.yml) and its
  condition in [CI](../../.github/workflows/ci.yml).
- [Release policy](../../.github/release-policy.json) with `release.metadata`
  and `release.packageRules`.
- [Study result](../performance/dynamic-reachability.md) and
  [D-064](D-064-dynamic-reachability-study-outcome.md).

### Sources

- [xUnit.net: What's new in v3](https://xunit.net/docs/getting-started/v3/whats-new) (primary source; retrieved 2026-12-02)
  Explicit tests are "normally not run unless it is requested"; tests not run are "reported in runners as "not run"".
- [Microsoft Learn: Unit testing best practices](https://learn.microsoft.com/dotnet/core/testing/unit-testing-best-practices) (primary source; retrieved 2026-12-02)
  "You can also keep your unit tests in a separate project from your integration tests."
- [GitHub Docs: Troubleshooting required status checks](https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/collaborating-on-repositories-with-code-quality-features/troubleshooting-required-status-checks) (primary source; retrieved 2026-12-02)
  A workflow skipped by path filtering leaves its checks pending; a job skipped by a conditional reports success.
- [GitHub Docs: Workflow syntax for GitHub Actions](https://docs.github.com/en/actions/writing-workflows/workflow-syntax-for-github-actions) (primary source; retrieved 2026-12-02)
  "Scheduled workflows run on the latest commit on the default branch."
- [GitHub Docs: Manually running a workflow](https://docs.github.com/en/actions/managing-workflow-runs-and-deployments/managing-workflow-runs/manually-running-a-workflow) (primary source; retrieved 2026-12-02)
  "To trigger the `workflow_dispatch` event, your workflow must be in the default branch."
