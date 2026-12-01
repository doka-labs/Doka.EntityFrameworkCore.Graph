namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains actual original/applied settings for explicit owned-session restoration.</summary>
internal sealed record WriterOwnedSessionProfile(
    WriterSessionFacts Original,
    WriterSessionFacts Applied
);
