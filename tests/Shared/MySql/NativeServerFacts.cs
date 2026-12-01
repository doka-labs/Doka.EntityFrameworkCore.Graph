namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed record NativeServerFacts(
    string Version,
    int InnoDbPageSize,
    string InnoDbDefaultRowFormat,
    string CharacterSet,
    string Collation,
    string Isolation,
    string SqlMode,
    string ReadOnlyMode
);
