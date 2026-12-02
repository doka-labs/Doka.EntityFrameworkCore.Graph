namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphManifestCodeGenerator
{
    private sealed partial class ProfileWriter
    {
        private object?[]? Adjacency(
            GraphAdjacencyDescriptor? adjacency,
            bool includeShape = true
        ) => adjacency is null
            ? null
            :
            [
                adjacency.Declaration.TablePrefix, adjacency.Declaration.Schema, adjacency.Declaration.CompactNodes,
                adjacency.Declaration.CompactOriginals,
                AdjacencyTables(adjacency, includeShape),
                adjacency
                    .Originals
                    .Select(AdjacencyOriginal)
                    .ToArray(),
                adjacency
                    .Endpoints
                    .Select(AdjacencyEndpoint)
                    .ToArray(),
                adjacency.Declaration.OnlineRebuild,
            ];

        private object?[] AdjacencyTables(
            GraphAdjacencyDescriptor adjacency,
            bool includeShape
        ) =>
        [
            1,
            adjacency
                .Tables
                .Select(table =>
                    new object?[] { (int)table.Role, table.EntityName, table.TableName, table.Schema })
                .ToArray(),
            includeShape
                ? _descriptor.StorageShape?.Format
                : null,
            includeShape
                ? _descriptor.StorageShape?.Document
                : null,
            includeShape
                ? _descriptor.StorageShape?.DigestHex
                : null,
            includeShape
                ? adjacency
                    .Checks
                    .Select(check => new object?[] { check.EntityName, check.Sql.ToArray() })
                    .ToArray()
                : null,
        ];

        private object?[] AdjacencyOriginal(
            GraphAdjacencyOriginalDescriptor original
        ) =>
        [
            original.Slot,
            original.SourcePaths.ToArray(),
            original.PrincipalTable.Name,
            original.PrincipalTable.Schema,
            original
                .ScopeTuple
                .Select(Property)
                .ToArray(),
            original
                .LogicalTuple
                .Select(Property)
                .ToArray(),
            original
                .PhysicalTuple
                .Select(Property)
                .ToArray(),
            original
                .ScopedPrincipalTuple
                .Select(Property)
                .ToArray(),
            original
                .WitnessTuple
                .Select(Property)
                .ToArray(),
        ];

        private object?[] AdjacencyEndpoint(
            GraphAdjacencyEndpointWitnessDescriptor endpoint
        ) =>
        [
            endpoint.Slot,
            endpoint.NodeSourcePath,
            endpoint.PrincipalEntityName,
            endpoint.PrincipalTable.Name,
            endpoint.PrincipalTable.Schema,
            Key(endpoint.CanonicalKey),
            endpoint
                .PrincipalTuple
                .Select(Property)
                .ToArray(),
            endpoint
                .WitnessTuple
                .Select(Property)
                .ToArray(),
            endpoint
                .CanonicalEqualityTuple
                .Select(Property)
                .ToArray(),
            Constant(endpoint.SelectedKind),
            (int)endpoint.Side,
        ];

        private static object?[]? Property(
            GraphPropertyDescriptor? property
        ) => property is null
            ? null
            : [property.EntityName, property.Name];

        private static object?[]? Proof(
            GraphPrivateProofDescriptor? proof
        ) => proof is null
            ? null
            : [proof.TableName, proof.Schema, proof.Version, proof.Incarnation];
    }
}
