namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Records the proved number of roots, actual event count, change direction and common endpoint.</summary>
internal readonly record struct MySqlGraphJournalSeed(
    int Roots,
    long Events,
    int Direction,
    int Axis
);
