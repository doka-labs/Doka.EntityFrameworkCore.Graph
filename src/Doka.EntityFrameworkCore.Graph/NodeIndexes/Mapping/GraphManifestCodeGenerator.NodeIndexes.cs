namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphManifestCodeGenerator
{
    private sealed partial class ProfileWriter
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Writes the optional closed node-index grammar using existing expression and key codecs.</summary>
        private object?[] NodeIndexes() => _descriptor
            .NodeIndexes
            .Select(index => (object?)new object?[]
            {
                index.Name,
                (int)index.Kind,
                (int)index.Storage,
                (int)index.Visibility,
                index.Dimensions,
                index.SortKeyType is null
                    ? null
                    : Type(index.SortKeyType),
                index.Descending,
                (int)index.NullOrder,
                index
                    .Sources
                    .Select(source => new object?[]
                    {
                        source.SourcePath,
                        Expr(source.Membership),
                        source
                            .Coordinates
                            .Select(Expr)
                            .ToArray(),
                        Key(source.SortKey),
                        source
                            .Properties
                            .Select(Property)
                            .ToArray(),
                    })
                    .ToArray(),
                index.Tables is not { } tables
                    ? null
                    : new object?[]
                    {
                        tables.HeaderEntityName,
                        tables.GenerationEntityName,
                        tables.NodeEntityName,
                        tables.GraphColumns.ToArray(),
                        tables.NodeKeyColumns.ToArray(),
                        tables.SortColumns.ToArray(),
                    },
                index.RevisionOwner is not { } owner
                    ? null
                    : new object?[] { owner.EntityName, owner.GraphColumns.ToArray() },
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
