using Doka.EntityFrameworkCore.Graph.Migrations.Tests;

[assembly: AssemblyFixture(typeof(GraphMigrationFixture))]
[assembly: Parallelization(Mode = ParallelMode.All, Algorithm = ParallelAlgorithm.Conservative)]
