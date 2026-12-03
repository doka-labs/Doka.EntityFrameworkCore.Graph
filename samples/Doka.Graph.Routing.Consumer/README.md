# Public routing consumer

## Run

With .NET 10 and Docker running, choose this project in Rider and click **Run**, or:

```sh
dotnet run --project samples/Doka.Graph.Routing.Consumer
```

[Program.cs](Program.cs) runs [RoutingDemo](RoutingDemo.cs), starts its own MariaDB
12.3 and seeds three stops, three links, availability windows and constant duration
profiles. It permits departure from 08:00 UTC onwards and unrestricted waiting at
intermediate stops, without first-departure or arrival deadlines and without wait budgets.
It prints the cheapest route and earliest journey, closes one link for
an hour and shows the changed result, then changes a fare explicitly. Expected
fares are 0.30, 0.40 and 0.25; arrivals change from 08:04 to 08:10 UTC.
See [execution options](../README.md) for external servers and cancellation.

This independent executable references only the MySQL Graph project. It uses the public API without
friend access, reflection, SQL inspection, or a local routing algorithm. The Host supplies a configured
`RoutingGraphContext`, an appropriate consistent transaction, cancellation, and commit or rollback.
`RoutingService` borrows those resources. It does not create a database or commit a transaction.

`RoutingStop` and `RoutingLink` are ordinary Host entities. `RoutingGraph` provides typed
`long` graph, node, and original-edge identities independently of those entity classes. A directed
multigraph permits parallel original links and self edges. The example declares private version and
incarnation storage plus adjacency storage explicitly.

## Mapping and time

`RoutingGraphContext` declares UTC `datetime(6)` columns, restores UTC Kind on Host reads, and stores
`TimeSpan` values as exact signed `bigint` ticks. Graph request instants retain their full .NET ticks;
stored graph boundaries use the mapped microsecond precision. The example's explicit input converter
interprets non-UTC inputs as a fixed UTC+02:00 clock. This is an illustrative Host convention, independent
of the named calendar time zones. Production Hosts select their own input convention. UTC input is
already an instant and bypasses this interpretation.

The mapping includes nonnegative and signed `long` and `decimal` cost roles. Decimal storage is
`decimal(65,28)`; it retains the full exact .NET decimal value range. Optional cost
is a separate role: a missing value stays missing. Only `Fallback` explicitly substitutes seven.

Stop and link availability use graph-owned child window rows. `GraphWindowSet.Empty` withdraws
availability while preserving the owner, identity and unrelated Host data. Extend unions contributions;
withdraw can split owned windows. Single-interval storage is a separate representation: it requires
an explicit presence field to distinguish empty from unbounded availability and rejects disconnected
results. The external acceptance tests map that representation separately.

UTC periodic rules and monthly calendar rules are structured data. Calendar rules declare zone,
missing-day, gap, fold and generated-window policy. Each exception belongs to its selected rule;
it cannot cut a sibling rule or an independent finite window. Clearing UTC rules deletes their rows.
Clearing calendar rules explicitly sets `Enabled` to false and retains Host rule data.

Duration sections declare a half-open departure domain and either a constant or an exact affine
function. Rates use a signed tick numerator and positive tick denominator. This mapping permits
nonFIFO profiles; a Host that requires FIFO must declare `RequireFifo()`. Complete affected-owner
coverage and selected invariants are checked before a mutation or controlled Host save succeeds.
Changing availability does not invent or extend independent duration sections.

## Calls

Within the Host's consistent transaction:

```csharp
var service = new RoutingService(host);
var cheap = await service.CheapestAsync(1, 4, instantUtc, token);
var early = await service.EarliestAsync(1, 4, readyUtc, lastDepartureUtc, lastArrivalUtc,
    maximumVisitWait: null, maximumTotalWait: null, token);
await service.SetFareAsync(11, 0.125m, token);
await service.CloseAsync(11, GraphWindowSet.Create([
    new GraphTimeWindow(closedFromUtc, closedUntilUtc)]), token);
```

`AsOf` chooses a snapshot of availability, while journey terminals evaluate availability along timed
traversals. `Structural()` explicitly clears a temporal snapshot. `DepartAt` fixes the first actual
departure; `DepartNoEarlierThan` allows initial delay. Initial delay is excluded from fastest duration
and intermediate waiting. First-departure and arrival deadlines are independently optional and
inclusive. A mapped per-link availability rule overrides the request's default rule.

Exact terminals prove their requested result or throw on a budget stop. `ExploreMinimumAsync` and
the four journey exploration terminals retain an explicit incomplete result and optional incumbent.
A candidate alone does not prove an optimum. `InspectSupport` reports the same selected mapping and
terminal prerequisites without executing the query.

For ordinary tracked Host edits, call `SaveGraphHostChangesAsync(host.SaveChangesAsync, token)` inside
the Host transaction. Graph mutations do not synchronize tracked entities. After graph-side writes,
read authoritative Host state with a new context or an appropriate no-tracking query. Version tokens
remain subject to graph identity and incarnation; a no-op does not relax a stale precondition.

The [external consumer tests](../../tests/Doka.EntityFrameworkCore.Graph.Consumer.Tests) execute
literal cost, temporal and journey oracles against the shared pinned MariaDB fixture. Each case owns
its database. They cover positive results, invalid state, no-ops, version conditions, cancellation,
exact net effects and Host rollback; their expected answers contain no consumer-side solver.

## Verify the actual demonstration

The public `RoutingDemo.RunAsync` entry accepts an empty caller-owned schema,
the native server version, a borrowed `TextWriter`, and an explicit
`CancellationToken`. The console entry uses that same scenario. Consumer
tests invoke it directly with isolated databases and check its reported
results and final database state; they do not substitute an independently
seeded service scenario for the demo. The fresh-process startup check of the
tooling test project continues to check Docker client initialization.
