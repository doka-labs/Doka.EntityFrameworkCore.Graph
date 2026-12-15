[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Benchmarks")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.MySql.Tests")]

// WHY: The optional SafeMigrations companion ships inside this package and builds typed journal operations from the
// internal journal definition and schema; both assemblies always carry the same version.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations")]
