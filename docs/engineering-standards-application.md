# Engineering standards application

Adopted on November 19, 2026. This record identifies the central standards
snapshot applied to Graph and explains its project-specific application.
The self-contained [English catalog](engineering-standards.md) contains the
rules needed by repository readers. This application record does not replace
that catalog, duplicate API contracts, accept proposed ADRs, or authorize
additional dependencies, infrastructure, releases, or publication.

## Adopted source identity

The two source documents were captured on November 19, 2026. Their SHA-256
fingerprints identify exact source bytes independently of a mutable working
copy. Repository readers need neither the original working environment nor
private planning documents to understand the applied rules below.

| Central document | Snapshot | SHA-256 |
| --- | --- | --- |
| Engineering Standards catalog | November 19, 2026 | `cd554e9873131182c4f36cbe3ea8e0448c0e1e183e5245015049487690aef1c0` |
| Repo Standard for Doka projects | Captured November 19, 2026 | `8167f674a72659d5b199a77d50a5f145b20acbd397385f204f82d928f05931de` |

The central repo-layout template was developed for a new product with a
different package and fixture portfolio. Graph applies its common rules while
retaining the previously selected contracts documented here. A template's
package version, target list, or new-project deferral does not silently replace
a qualified Graph baseline or remove an implemented capability.

## Implementation and product scope

The catalog governs implementation architecture, code, APIs, tests, samples,
and implementation documentation. Product specifications separately select
behavior and scope. Neither source-size guidance nor a shorter implementation
path justifies dropping agreed behavior.

The approximately 40-line method and 400-line file guidelines identify review
candidates, not automatic correctness failures. Split genuinely mixed
responsibilities and explain concrete exceptions. Do not introduce forwarding
layers, closures, per-row objects, or new allocations merely to meet a count.
Maintain the existing exact numeric, native identity, query translation,
resource ownership, and cleanup contracts while making those changes.

## Runtime and dependency baseline

Graph remains a .NET 10 library and qualification portfolio. The November 21,
2026 dependency update selects SDK 10.0.404 and EF 10.0.15, Doka MySql 10.7.0,
SafeMigrations 10.7.3 and MySqlConnector 3.0.0. Adopting the central template
itself did not authorize a framework migration; the subsequent explicit update
keeps framework-aligned packages on .NET 10. Exact qualification versions and
shipping compatibility floors remain in
[central package management](../Directory.Packages.props). Shipping package
metadata and exact private-ABI pins already serve actual package consumers;
they are retained even though a new-project template defers that work.

New dependencies retain the explicit approval requirement. On November 19,
2026, the decision-maker separately approved `JetBrains.Annotations` 2026.2.0
as a private build reference, `coverlet.collector` 10.1.1 only for tests, and
`dotnet-reportgenerator-globaltool` 5.6.0 as a repository-local tool.
These approvals do not migrate the test platform or approve other packages.
Tooling qualification must establish the intended effect:
annotations must introduce no shipping assembly or package dependency, and
coverage must contain actual instrumented shipping-assembly data rather than
an empty report. Ordinary execution does not implicitly enable coverage or
benchmark measurements.

The report-tool manifest resides in
[`.config/dotnet-tools.json`](../.config/dotnet-tools.json). This uses the
conventional manifest location discovered by Dependabot's NuGet updater,
rather than retaining a root manifest that only the CLI discovers. The
repository-root `dotnet tool restore` and reporting commands remain valid;
no global tool installation follows from this change.

The explicitly requested [Dependabot configuration](../.github/dependabot.yml)
maintains NuGet, SDK and actual Docker-catalog inputs. Scoped framework-line
exclusions include .NET 11 prereleases and stable versions, including Doka's
published 11.x line, without suppressing independent tool-version updates.
No CI or release workflow is introduced. Package publication prerequisites,
including the new NestedSet coexistence dependency, stay visible until valid
versions and actual integration evidence are available.

## Test platform and resource policy

The existing xUnit v3 `mtp-off`/VSTest baseline remains selected. A migration
to Microsoft Testing Platform requires separate package, discovery, runner,
coverage, and Rider qualification; a reference to another project's platform
does not perform that migration. A coverage collector must match the selected
platform. No additional runtime target is required for the qualification.

Graph retains the eight-worker conservative resource bound and the existing
parallel mode rather than copying an unbounded CPU-derived template default.
The portfolio can start multiple native servers and build child benchmark
programs; its aggregate memory, server, and file-descriptor contract includes
that cost. The bound is an explicit concurrency/resource policy, not a
performance assertion or an elapsed-time test gate.

Native engine qualification uses separate engine-selected processes with
shared engine fixtures and isolated test databases. The portable multi-target
selection remains an explicit supported selection. These choices are governed
by [testing](testing.md) and the existing
[test-lane proposal](decisions/D-066-explicit-test-lanes-and-timeout-ownership.md).
Do not remove their limits or serialize independent cases merely to make
the layout resemble another repository.

Test method names use `Method_Scenario_ExpectedBehavior`. Name changes must
preserve discovery, data-row identity, explicit-lane selection, and literal
child-process filters. A test owns one coherent Arrange/Act/Assert sequence;
multi-step rollback or recovery belongs together in Act, with observations
captured for the final assertions. The real executable demo entry points are
tested for their demonstrated outcomes, independently of the fresh-process
container-startup checks.

On November 19, 2026, the decision-maker expressly selected descriptive test
names as the documentation for framework-required Fact/Theory entry methods.
Those entry methods do not additionally require repetitive XML comments.
Meaningful XML documentation remains required for their test classes and
helpers where it explains a contract, invariant, lifetime, or non-obvious
scenario. Public shipping APIs retain their complete XML documentation
requirement. This narrow test-entry exception is not an exemption for sample
APIs, fixture ownership contracts, benchmarks, or ordinary helper methods.

## Database image and environment policy

All retained native and portable engine versions belong to the shared
[image catalog](../docker/database-images.Dockerfile) consumed by tests,
samples, and benchmarks. Preserve the complete
Graph target matrix instead of replacing it with a smaller template list.
Qualify the actual registry artifact when pinning it: PostgreSQL and native
MySQL/MariaDB use available multi-platform index digests, whereas the selected
SQL Server registry artifacts expose single-platform amd64 manifests. SQL
Server therefore retains an explicit single-platform manifest-pin exception
and secondary-provider status. It is not natively qualified on the ARM host.

MySQL/MariaDB server and database defaults explicitly use `utf8mb4` and
`utf8mb4_unicode_ci`; deliberate collation-specific cases keep their own
qualified contracts. MariaDB 12.3 remains the default target. Native memory,
swap, and file-descriptor limits remain documented environment prerequisites;
they are not requirements imposed on Graph consumers' databases.

## Source, build, and repository organization

The six shipping packages retain their Core, common EF, and provider boundary.
The solution may group that portfolio more deeply than a four-package template.
Feature slices, genuine topic-partial families, central imports, and explicit
assembly metadata remain the organization rules within those boundaries.

Ordinary shared test configuration belongs to its common props layer. Actual
post-build child-program dependency closure and shipping private-ABI package
metadata remain in their owning targets. Removing every targets file because
a new project did not yet need one would remove required behavior.

The dynamic-reachability study is an explicitly retained comparison consumer.
It is not a generic workflow framework and is not removed merely because the
initial template defers unrelated `eng/` tooling.

The `.fastembed_cache` ignore entry remains a narrow environment-defense
exception: external local tooling previously generated large disposable cache
trees in the repository. The entry prevents accidental staging; it does not
make that cache part of Graph, introduce a Graph dependency, or authorize
global configuration changes. Unrelated stale ignore patterns do not follow
from this exception.

## Documentation and decision records

Graph keeps its existing self-contained contracts, architecture rationale,
delivery crosswalks, and qualification ledgers. Their owners and purposes are
distinct: XML documents API contracts, guides explain usage, ADRs explain
decisions, and execution ledgers identify actual targets and limitations.
Existing evidence and the history of invalid approvals are not deleted to
imitate the smaller initial documentation layout of a new project.

The [decision index](decisions/README.md) points to each record; a record's
frontmatter is authoritative for its current status and relationships.
The [approval audit](decisions/decision-audit.md) preserves historical
provenance without granting acceptance. The corpus currently retains its
existing accepted and proposed records; implementation authorization and
passing tests do not change their status.

MADR `date` identifies the latest actual update and equals the last
`Decision History` date. The first history entry preserves the real recording
date. The November 19 migration appends its actual event instead of rewriting
old events or inventing an earlier approval. New substantive edits follow
the same rule and the [profile](decisions/MADR-PROFILE.md).

Repository prose remains US English and ASCII unless an explicit localization
decision authorizes designated artifacts. No additional product language is
selected by the catalog's general localization provision.

## Deferred work and verification

CI workflows, publication, release automation, coverage thresholds, and
community process files remain separately commissioned work. The November 21
request separately authorizes dependency-update proposals through Dependabot;
it does not authorize those CI or release responsibilities. Coverage
measurement/reporting and actual sample verification are implementation
requirements; they are not deferred merely because CI is deferred.

Every completed adjustment needs evidence appropriate to its contract.
Compiler success does not prove callback lifetime, SQL values, native
transactions, exact numeric behavior, memory equivalence, or performance.
Whole-tree inventory counts and old inspection totals are not counts of
confirmed defects. Qualification records keep selected targets, unexecuted
profiles, known external boundaries, and actual artifact versions separate.
