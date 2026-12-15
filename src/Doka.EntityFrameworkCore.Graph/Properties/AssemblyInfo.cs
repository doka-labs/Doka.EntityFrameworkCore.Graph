[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Benchmarks")]

// WHY: The provider packages implement the internal relational execution, mapping and proof contracts of this
// facade; the pack step pins them to this exact version because they share this private ABI.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.MySql")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Postgres")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Sqlite")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.SqlServer")]

[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.MySql.Tests")]
