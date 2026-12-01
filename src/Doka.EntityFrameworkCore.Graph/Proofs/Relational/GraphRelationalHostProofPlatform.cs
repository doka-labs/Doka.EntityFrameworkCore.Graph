namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies the selected provider's actual ADO objects without interpreting graph rules.</summary>
internal abstract class GraphRelationalHostProofPlatform
{
    /// <summary>Gets the provider's actual same-lease session implementation.</summary>
    internal abstract GraphRelationalReadPlatform ReadPlatform { get; }

    /// <summary>Recognizes only the provider's genuine command implementation.</summary>
    internal abstract bool IsNativeCommand(
        DbCommand command
    );

    /// <summary>Recognizes the provider's supported native parameter implementations.</summary>
    internal abstract bool IsNativeParameter(
        DbParameter parameter
    );

    /// <summary>Recognizes the genuine provider reader before Host executed callbacks observe it.</summary>
    internal abstract bool IsNativeReader(
        DbDataReader reader
    );
}
