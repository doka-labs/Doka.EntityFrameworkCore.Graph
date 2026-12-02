namespace Doka.EntityFrameworkCore.Graph;

[PublicAPI]
public static partial class GraphContextExtensions
{
    /// <summary>Creates typed graph access bound once to this context's actual model and current rental.</summary>
    /// <typeparam name="TAccess">The declared graph access type with a public parameterless constructor.</typeparam>
    /// <param name="context">The existing host-owned context.</param>
    /// <returns>A new access object borrowing this context without taking ownership.</returns>
    /// <remarks>
    /// The definition must exist in the finalized model and use the registered native graph provider policy.
    /// This method initializes EF model metadata when needed, performs no graph-data IO and saves no changes.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="context" /> is null.</exception>
    /// <exception cref="ObjectDisposedException">
    /// The host context has been disposed or returned to its pool.
    /// </exception>
    /// <exception cref="GraphMappingException">The access definition or its key types are not qualified.</exception>
    /// <exception cref="InvalidOperationException">The matching graph services have not been registered.</exception>
    public static TAccess Graph<TAccess>(
        this DbContext context
    )
        where TAccess : GraphAccess, new()
    {
        ArgumentNullException.ThrowIfNull(context);
        var binding = GraphBinding.Create(context, typeof(TAccess));
        var access = new TAccess();
        access.Bind(binding);

        return access;
    }
}
