namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Compares declared CHECK expressions and recognizes generated predicate rewrites.</summary>
/// <remarks>Physical table inspection consumes this closed grammar without owning SQL syntax state.</remarks>
internal static partial class MySqlGraphCheckGrammar
{
    private sealed class CheckSyntaxException : Exception;
}
