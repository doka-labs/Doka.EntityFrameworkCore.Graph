using System;
using Doka.EntityFrameworkCore.Graph;
using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore;
#if GUARDED
using System.Linq;
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.MySql;
#endif

var builder = new DbContextOptionsBuilder();
builder.UseMySql(
    "Server=localhost;Database=Probe;User ID=probe;Allow User Variables=true",
    MySqlServerVersion.MariaDb(new Version(12, 3, 4)),
    static native => native.UseGraphs());

#if GUARDED
builder.UseMySqlSafeMigrations();
var handler = builder.Options.Extensions.OfType<ISafeMigrationExtension>().Single();

if (handler.ContractId is not "Doka.Graph.MySqlJournal")
{
    throw new InvalidOperationException("The published application did not activate the Graph journal handler.");
}
#endif
