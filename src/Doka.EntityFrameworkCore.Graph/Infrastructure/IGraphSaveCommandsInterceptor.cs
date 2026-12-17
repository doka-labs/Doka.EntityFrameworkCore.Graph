namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks the tracked changes of a save at the points where EF Core turns them into database commands.</summary>
/// <remarks>
/// <para>
/// Register an implementation like any other EF Core interceptor, with <c>AddInterceptors</c> or as an
/// <see cref="IInterceptor" /> service of the context. It takes effect in every save of a context that is configured
/// with <c>UseGraphs</c>, including saves that change no graph and coordinated Host saves. While an implementation
/// is registered, Graph rejects every save whose command services are replaced or wrapped, also on a model without a
/// graph, because such a service would skip the check.
/// </para>
/// <para>
/// <see cref="SavingCommands" /> runs once per save attempt, after every <see cref="SaveChangesInterceptor" />, and
/// <see cref="ExecutingBatch" /> before each command batch with the entries of exactly that batch. A value that other
/// code changes during the save therefore reaches the check of its own batch before it is sent. Checking only the
/// given entries keeps the cost of a save linear in its size.
/// </para>
/// <para>
/// An exception from either method aborts the save before the affected batch is sent. Graph restores its own state
/// as for any other failed save, and EF Core rolls back the commands that it already sent.
/// </para>
/// </remarks>
[PublicAPI]
public interface IGraphSaveCommandsInterceptor : IInterceptor
{
    /// <summary>Runs once per save attempt before EF Core sends the first command.</summary>
    /// <param name="context">The saving context.</param>
    void SavingCommands(
        DbContext context
    );

    /// <summary>Runs before EF Core sends one command batch.</summary>
    /// <param name="context">The saving context.</param>
    /// <param name="entries">
    /// The entries whose commands the batch contains, in command order. Code that runs during the save can change the
    /// state of an entry after EF Core built its command, so judge an entry by being in the batch, not only by its
    /// current state.
    /// </param>
    void ExecutingBatch(
        DbContext context,
        IReadOnlyList<IUpdateEntry> entries
    );
}
