[assembly: AssemblyFixture(typeof(ProviderDatabaseFixture))]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Migrations.Tests")]
[assembly: Parallelization(
    Mode = ParallelMode.All,
    Algorithm = ParallelAlgorithm.Conservative)]
