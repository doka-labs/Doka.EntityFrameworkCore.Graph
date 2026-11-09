[assembly: AssemblyFixture(typeof(GraphDatabaseFixture))]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Migrations.Tests")]
[assembly: Parallelization(
    Mode = ParallelMode.All,
    Algorithm = ParallelAlgorithm.Conservative)]
