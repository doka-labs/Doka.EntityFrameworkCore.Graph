namespace Doka.Graph.Scim.Consumer;

/// <summary>Defines the four resource kinds accepted by the example membership schema.</summary>
public static class ScimResourceKinds
{
    /// <summary>Identifies a User resource.</summary>
    public const byte User = 0;

    /// <summary>Identifies a Group resource.</summary>
    public const byte Group = 1;

    /// <summary>Identifies a Device resource.</summary>
    public const byte Device = 2;

    /// <summary>Identifies an EndpointApp resource.</summary>
    public const byte EndpointApp = 3;
}
