namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains the native registration type while sharing preservation of the Host compiler.</summary>
internal sealed class MySqlGraphPagingCompilationContextFactory
    : GraphRelationalPagingCompilationContextFactory
{
    public MySqlGraphPagingCompilationContextFactory(
        IServiceProvider services
    )
        : base(services) { }
}
