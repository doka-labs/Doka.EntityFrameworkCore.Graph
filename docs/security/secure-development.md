# Secure development

## Review the boundary that changed

A pull request that changes a trust boundary of the
[security design](security-design.md#trust-boundaries) updates the threats,
controls and assurance cases there and the invariants in
[SECURITY.md](../../SECURITY.md) in the same pull request; the review checks
that the controls still hold. Every pull request needs one approval and
resolved review threads under the ruleset `main` before it can be merged.

## Developer knowledge

The [contributing guide](../../CONTRIBUTING.md) lists the product rules, the
[architecture decisions](../decisions/README.md) record the reasons behind
each contract, and the security design names the threats a change must keep
in mind.

## Input validation

| Untrusted input | Where it is checked | Evidence |
| --- | --- | --- |
| Page positions from clients | an imported position is parsed only up to a size limit and checked against its envelope, version, order components and the binding of the importing query; a failed check is `InvalidPosition` before any database command ([GraphPagePosition.cs](../../src/Doka.EntityFrameworkCore.Graph/Queries/Paging/GraphPagePosition.cs)) | `Import_Import_RejectsOversizedInputBeforeParsing` and `Import_Import_RejectsIncompatibleEnvelopesAndOrderComponents` in [GraphPagePositionTests.Import.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Queries/GraphPagePositionTests.Import.cs); `Select_Import_RejectsMissingExtraAndWrongTypedComponentsBeforeNativeIo` in [GraphPagingIntegrationTests.Select.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphPagingIntegrationTests.Select.cs) |
| Version proofs from clients | an imported proof is checked against its envelope, role and store; a failed check is `InvalidVersionProof` before any database command ([GraphVersionTransport.cs](../../src/Doka.EntityFrameworkCore.Graph/Mutations/Versioning/GraphVersionTransport.cs)) | `Import_Import_RejectsCrossRoleAndCrossStoreReplay` in [GraphVersionTransportTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Proofs/GraphVersionTransportTests.cs) |
| Node references | a reference is accepted only by the graph, instance and store that issued it; a foreign reference is rejected before its key is used | `NodeKey_Foreign_StoreReferencesAreRejectedBeforeExposingTheNodeKey` in [GraphReferenceStoreBindingTests.NodeKey.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphReferenceStoreBindingTests.NodeKey.cs) |
| Keys and filter values | values reach the database only as command parameters through the type mapping of their property; a filter that EF Core cannot translate fails instead of running on the client ([D-030](../decisions/D-030-native-structural-reads-and-host-view-ownership.md)) | `Observe_ReusedQueryDescriptions_BindFreshCaptureValuesBetweenCompletedLogicalCalls` in [GraphTraversalAdmissionTests.Observe.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.Observe.cs); `WhereTraversalNodes_RowDependentUntranslatablePredicates_FailWithoutRunningClientCall` in [GraphTraversalAdmissionTests.WhereTraversalNodes.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Queries/GraphTraversalAdmissionTests.WhereTraversalNodes.cs) |
| Query budgets | every limit of `GraphQueryOptions` must be zero or positive; a negative limit is rejected before any query work ([GraphQueryOptions.cs](../../src/Doka.Graph/Execution/GraphQueryOptions.cs)) | `Constructor_DirectScopeConstruction_CannotBypassOptionValidation` in [GraphExecutionScopeTests.Constructor.cs](../../tests/Doka.Graph.Tests/Execution/GraphExecutionScopeTests.Constructor.cs) |
| Graph data written by users | the final duration of a temporal edge is checked against its contract when the application saves it through a controlled Host save; an invalid value fails the save and leaves the atomic state unchanged | `SaveGraphHostChangesAsync_ControlledHost_SaveValidatesFinalDurationAndPreservesFailedAtomicState` in [RoutingTemporalConsumerTests.SaveGraphHostChangesAsync.cs](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests/RoutingTemporalConsumerTests.SaveGraphHostChangesAsync.cs) |
| Generated compiled models | the manifest, the known access types and the node-index inventory of a compiled model are read against a closed grammar; a malformed, foreign or unloadable entry is `InvalidManifest` ([D-076](../decisions/D-076-type-token-model-annotations.md)) | `GetHostProofIndex_ActualGeneratedIndex_RejectsMalformedInventoryOrManifestWithoutTypeFallback` in [GraphHostProofModelIndexTests.GetHostProofIndex.cs](../../tests/Doka.EntityFrameworkCore.Graph.Tests/Proofs/GraphHostProofModelIndexTests.GetHostProofIndex.cs) |

Each check accepts what is valid and rejects the rest; none is a list of
forbidden values. The shape of the graph data itself is not restricted:
cycles, high degrees and large graphs are bounded by the query budgets, as
the [security design](security-design.md#exhaustion-through-large-or-hostile-graphs)
describes.

## Hardening

| Mechanism | Where it is turned on |
| --- | --- |
| Nullable reference types, analyzers at `latest-Recommended`, code style in the build and warnings as errors | `Directory.Build.props` |
| Public API files, so that every change of the public API is visible | `Microsoft.CodeAnalysis.PublicApiAnalyzers` in `src/Directory.Build.props` |
| No `unsafe` code in the packages | no project sets `AllowUnsafeBlocks` |
| Values reach the database only as parameters | [assurance case](security-design.md#values-reach-the-database-only-as-parameters) |
| Imported positions and proofs are checked before IO | [assurance case](security-design.md#imported-positions-and-proofs-are-checked-before-io) |
| Budget stops are never complete answers | [assurance case](security-design.md#budget-stops-are-never-complete-answers) |
| The application owns its transaction | [assurance case](security-design.md#the-application-owns-its-transaction) |
| Diagnostics disclose no graph values | [assurance case](security-design.md#diagnostics-disclose-no-graph-values) |

Trimming and native AOT are not qualified; the packages make no trimming or
AOT promise ([limitations](../limitations.md)).

## Static analysis and dependency review

| Check | Where it runs | What it blocks |
| --- | --- | --- |
| .NET analyzers at `latest-Recommended` with warnings as errors, code style in the build, and the public API files (`Directory.Build.props`) | every build, locally and in CI | a build with an analyzer warning or an undeclared public API change |
| Code style (`code-style.yml`) | `.github/workflows/ci.yml` | the required check `required / Required` |
| CodeQL default setup for C# and GitHub Actions | GitHub code scanning on pull requests and weekly | a merge with an error or a high or critical security alert (ruleset `main`) |
| Workflow lint: actionlint, zizmor and shellcheck (`workflow-lint.yml`) | `.github/workflows/ci.yml` | the required check `required / Required` |
| Dependency review (`dependency-review.yml`) | `.github/workflows/dependency-review.yml` on pull requests | the required check `dependency-review / Review` for a vulnerable or disallowed dependency |
| NuGet audit of every project for direct and transitive advisories (`dependency-audit.yml`) | every night on `main`, on other active lines through `release-lines.yml` | nothing in regular builds; the audit run fails and shows the advisory |
| Dependabot updates for NuGet, the .NET SDK, GitHub Actions and the database images | `.github/dependabot.yml` | nothing; each update runs the CI of its line |
| Actions pinned by full commit SHA | the Actions policy of the repository | a workflow that uses an action by tag |

## Dynamic analysis evidence

The core tests compare every search with independent oracles that enumerate
small graphs exhaustively, including adversarial sources that fail, cancel or
exceed budgets at each handoff. The database tests run against real servers
of every engine in containers: each MySQL and MariaDB engine, both SQLite
forms, PostgreSQL 15 to 19 and, on the x64 CI runners, SQL Server 2019, 2022
and 2025. Imported positions and version proofs are tested with edited,
foreign and oversized input. The
[test ownership](../support-and-qualification.md#test-ownership) lists the
projects. No fuzzing runs.

## Cryptographic boundary

Doka.EntityFrameworkCore.Graph encrypts and decrypts nothing and handles no
passwords or keys. It uses SHA-256 from the base class library to derive
stable names of schema objects and digests of mapping manifests, and
`RandomNumberGenerator` for the opaque ownership token of an online rebuild;
neither protects secrets. `System.Security.Cryptography.Pkcs` is a dependency
of the SQL Server adapter only to keep a patched version in the dependency
graph of the SQL Server client. Signing of tags, packages and attestations
happens in the release workflows, not in the library.

## Reports, advisories, and credentials

- Vulnerabilities are reported privately as the
  [security policy](../../SECURITY.md) describes; private vulnerability
  reporting is enabled for the repository.
- Secret scanning with push protection is enabled for the repository.
- The repository holds no credentials. The database tests create their
  servers and passwords per run. The release obtains a short-lived nuget.org
  API key through Trusted Publishing in the publish job; the only stored
  secret is the nuget.org user name `NUGET_USER` of the `nuget` environment.

## Primary sources

- [GitHub: About code scanning with CodeQL](https://docs.github.com/en/code-security/code-scanning/introduction-to-code-scanning/about-code-scanning-with-codeql)
- [GitHub: About dependency review](https://docs.github.com/en/code-security/supply-chain-security/understanding-your-software-supply-chain/about-dependency-review)
- [NuGet: Auditing package dependencies](https://learn.microsoft.com/nuget/concepts/auditing-packages)
- [GitHub: About secret scanning](https://docs.github.com/en/code-security/secret-scanning/introduction/about-secret-scanning)
- [NuGet: Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
