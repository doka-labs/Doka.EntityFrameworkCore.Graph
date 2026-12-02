namespace Doka.Graph;

/// <summary>Describes the independently established need for remaining recovery work.</summary>
[PublicAPI]
public enum GraphRecoveryRequirement
{
    /// <summary>No reliable conclusion about remaining recovery was established.</summary>
    Unknown,

    /// <summary>The completed qualified boundary established that no recovery remains.</summary>
    NotRequired,

    /// <summary>The observed durable state still needs qualified recovery or cleanup.</summary>
    Required,
}
