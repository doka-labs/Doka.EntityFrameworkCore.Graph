namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves actual target columns without requiring source-row access.</summary>
internal interface IGraphAdjacencyColumnValues
{
    /// <summary>Requires a mapped coordinate using the backend's existing failure contract.</summary>
    IProperty Property(
        string name
    );
}
