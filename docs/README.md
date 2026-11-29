# Documentation

Doka.EntityFrameworkCore.Graph adds typed graph operations to existing Entity
Framework Core models. These documents explain how to set it up and operate
it, what it supports, and why it is built the way it is; the API reference
describes every public type and member.

## How-to guides

| Document | Purpose |
| --- | --- |
| [Provider setup](guides/provider-setup.md) | Register an adapter and run graph work in a Host transaction with the isolation, retry, lock and permission requirements of each provider. |
| [Migrations](guides/migrations.md) | Apply the schema of graph mappings through EF Core migrations and compose them with SafeMigrations. |
| [Online rebuild](guides/online-rebuild.md) | Inspect, rebuild and recover derived storage while writers continue. |
| [Node indexes](guides/node-indexes.md) | Configure and query optional k-d and ordered indexes over graph references. |
| [Diagnostics](guides/diagnostics.md) | Collect the traces and metrics that Graph publishes. |
| [Errors and failure information](guides/errors.md) | React to error codes and to the state a failed write leaves behind. |
| [Troubleshooting](troubleshooting.md) | Find the cause and remedy of a symptom. |

## Reference

| Document | Purpose |
| --- | --- |
| [Support and qualification](support-and-qualification.md) | Supported frameworks, engines and dependencies, the tests behind them and their limits. |
| [Limitations](limitations.md) | Unsupported functions and known boundaries, by responsibility. |
| [Evidence ledger](evidence/coverage.md) | Dated qualification runs that the decision records cite as evidence. |

## Explanation

| Document | Purpose |
| --- | --- |
| [Architecture](architecture.md) | How responsibilities are divided between the packages and shared rules. |
| [Adjacency layouts](performance/adjacency-layouts.md) | Measurements of maintained adjacency against direct access. |
| [Dynamic reachability](performance/dynamic-reachability.md) | Measurements and results of the dynamic reachability study. |
| [Identity layouts](performance/identity-layouts.md) | Measurements of native and compact identity layouts. |
| [Mutation representations](performance/mutation-representations.md) | Measurements of native mutation representations. |
| [Scalability](performance/scalability.md) | Scalability workloads and the cost of a SCIM Host save. |
| [Structural search candidates](performance/structural-search-candidates.md) | Measurements of structural search and journey routes. |
| [Weighted searches](performance/weighted-searches.md) | Measurements of exact weighted search paths. |
| [Decisions](decisions/README.md) | The architecture decision records. |
