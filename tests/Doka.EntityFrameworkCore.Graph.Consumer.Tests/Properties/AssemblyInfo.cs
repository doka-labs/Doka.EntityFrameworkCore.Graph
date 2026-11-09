[assembly: AssemblyFixture(typeof(ConsumerDatabaseFixture))]
[assembly: Parallelization(
    Mode = ParallelMode.All,
    Algorithm = ParallelAlgorithm.Conservative)]
