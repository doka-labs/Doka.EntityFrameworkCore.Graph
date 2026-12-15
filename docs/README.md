# Documentation

Doka.EntityFrameworkCore.Graph adds typed graph operations to existing Entity
Framework Core models. These documents explain how to set it up and operate it,
what it supports, how it is released and secured, and why it is built the way it
is; the [API
reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.Graph/)
describes every public type and member.

## How-to guides

| Document | Purpose |
| --- | --- |
| [Provider setup](guides/provider-setup.md) | Register an adapter and run graph work in a Host transaction with the isolation, retry, lock and permission requirements of each provider. |
| [Migrations](guides/migrations.md) | Apply the schema of graph mappings through EF Core migrations and compose them with SafeMigrations. |
| [Online rebuild](guides/online-rebuild.md) | Inspect, rebuild and recover derived storage while writers continue. |
| [Node indexes](guides/node-indexes.md) | Configure and query optional k-d and ordered indexes over graph references. |
| [Query composition](guides/query-composition.md) | Join a Host query to reachability or filter by correlated existence. |
| [Diagnostics](guides/diagnostics.md) | Collect the traces and metrics that Graph publishes. |
| [Errors and failure information](guides/errors.md) | React to error codes and to the state a failed write leaves behind. |
| [Troubleshooting](troubleshooting.md) | Find the cause and remedy of a symptom. |
| [Deployment and recovery](runbooks/deployment-and-recovery.md) | Prepare a deployment and recover from failed writes, interrupted rebuilds and invalid derived storage. |
| [Release lines](operations/release-lines.md) | Prepare, activate and service a release line. |
| [Release publication](operations/release-publication.md) | Publish a version and recover from a failed publication. |
| [Verify a release](security/release-verification.md) | Check the signature, provenance and packages of a published release. |

## Reference

| Document | Purpose |
| --- | --- |
| [Support and qualification](support-and-qualification.md) | Supported frameworks, engines and dependencies, the tests behind them and their limits. |
| [Limitations](limitations.md) | Unsupported functions and known boundaries, by responsibility. |
| [Repository settings](operations/repository-settings.md) | The settings of the repository, the environment, Pages and nuget.org. |

## Explanation

| Document | Purpose |
| --- | --- |
| [Architecture](architecture.md) | How responsibilities are divided between the packages and shared rules. |
| [Release governance](release-governance.md) | The rules that every release follows. |
| [Release process](release-process.md) | The stages, attestations and guarantees of a release. |
| [Security design](security/security-design.md) | Trust boundaries, threats, controls and assurance cases. |
| [Secure development](security/secure-development.md) | The security checks of development and review. |
| [Adjacency layouts](performance/adjacency-layouts.md) | Measurements of maintained adjacency against direct access. |
| [Dynamic reachability](performance/dynamic-reachability.md) | Measurements and results of the dynamic reachability study. |
| [Identity layouts](performance/identity-layouts.md) | Measurements of native and compact identity layouts. |
| [Mutation representations](performance/mutation-representations.md) | Measurements of native mutation representations. |
| [Scalability](performance/scalability.md) | Scalability workloads and the cost of a SCIM Host save. |
| [Structural search candidates](performance/structural-search-candidates.md) | Measurements of structural search and journey routes. |
| [Weighted searches](performance/weighted-searches.md) | Measurements of exact weighted search paths. |
| [Decisions](decisions/README.md) | The architecture decision records. |
