namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains the existing native mapping responsible for a workspace command parameter.</summary>
internal sealed record GraphRelationalWorkspaceParameter(
    string Name,
    RelationalTypeMapping Mapping,
    object? Value,
    bool Nullable
)
{
    internal DbParameter Create(
        DbCommand command
    ) => Mapping.CreateParameter(command, $$"""@{{Name}}""", Value, Nullable);
}
