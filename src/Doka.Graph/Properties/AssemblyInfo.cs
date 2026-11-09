[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Benchmarks")]
[assembly: InternalsVisibleTo("Doka.Graph.Tests")]

// WHY: The EF facade consumes the same internal execution and numeric rules as core algorithms.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph")]

// WHY: EF protocol tests verify the real owner bridge against the same internal execution and budget rules.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Tests")]

// WHY: Native readers implement the same bounded source and budget contracts as the core algorithms.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.MySql")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Postgres")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Sqlite")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.SqlServer")]

// WHY: Native tests exercise real session and workset ownership with the existing core execution scope.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.MySql.Tests")]

// WHY: Native comparison tests select internal reference/candidate routes without public knobs.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Graph.Providers.Tests")]
