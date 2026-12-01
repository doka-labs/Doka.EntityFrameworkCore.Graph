namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Records physical integrity that schema metadata alone has not established.</summary>
internal enum GraphSchemaIntegrityObligation
{
    MultiSourceNodeIdentity,
    MultiSourceEdgeIdentity,
    UndirectedSimpleIdentity,
    MultiSourceEndpointIntegrity,
    FilteredSourceIdentity,
    ParticipationEndpointIntegrity,
    NativeAccessPathQualification,
    JoinBackedOwnerIntegrity,
    OwnerKindIntegrity,
    NativeRelationshipIntegrity,
}
