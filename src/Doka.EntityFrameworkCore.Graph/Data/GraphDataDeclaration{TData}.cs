namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reserves each payload type at declaration construction.</summary>
internal sealed class GraphDataDeclaration<TData> : GraphDataDeclaration
{
    internal GraphDataDeclaration(
        string name
    ) : base(name, typeof(TData)) { }
}
