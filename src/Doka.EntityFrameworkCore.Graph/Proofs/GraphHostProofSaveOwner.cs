namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Requires an actual native producer; no default owner or declaration grants save permission.</summary>
internal abstract class GraphHostProofSaveOwner
{
    /// <summary>Validates the real protected frame, rental, execution, native epoch and connection.</summary>
    internal abstract void ValidateFrame(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IRelationalConnection connection
    );

    /// <summary>Lends an EF child from the same already held native authority.</summary>
    internal abstract void BeginEfChild();

    /// <summary>Revokes the current child without committing or rolling back the Host transaction.</summary>
    internal abstract void EndEfChild();

    /// <summary>Forwards the first originating failure into the existing outer mutation failure owner.</summary>
    internal abstract void RecordPrimary(
        Exception primary
    );

    /// <summary>Forwards independent cleanup in observation order to that same outer failure owner.</summary>
    internal abstract void RecordCleanup(
        Exception cleanup
    );
}
