# Graph documentation

Start with the repository [README](../README.md) for installation and a first
operation. API contracts are maintained in the public XML documentation;
the guides below explain complete tasks and relevant execution boundaries.

| Task | Guide |
| --- | --- |
| Configure an adapter and Host transaction | [Provider setup](provider-quickstart.md) |
| Apply generated schema changes | [Migrations](migrations.md) |
| Inspect, rebuild, or recover derived storage | [Online rebuild](online-rebuild.md) |
| Configure optional spatial or ordered lookup | [Node indexes](node-indexes.md) |
| Observe actual operations and resource metrics | [Diagnostics](diagnostics.md) |
| Run selected functional, explicit, or benchmark lanes | [Testing](testing.md) |
| Understand responsibility and package boundaries | [Architecture](architecture.md) |
| Review design rationale and actual approval history | [Decisions](decisions/README.md) |

The [engineering catalog](engineering-standards.md) and its
[Graph application record](engineering-standards-application.md) identify
implementation rules and deliberate project choices. They do not select
new product scope or approve dependencies.

The [contract corpus](contracts.md), [delivery matrix](delivery-matrix.md),
and [qualification ledger](coverage.md) retain distinct contract, delivery,
and execution evidence. A test listed in a ledger is not evidence that
every provider or option combination has run on the current source.
