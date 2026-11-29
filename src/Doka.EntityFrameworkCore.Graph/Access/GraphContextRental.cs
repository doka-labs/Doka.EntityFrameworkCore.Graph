namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one borrowed context rental and its actual model without owning either lifetime.</summary>
internal readonly struct GraphContextRental
{
    private readonly DbContextId _contextId;
    private readonly IModel _model;

    private GraphContextRental(
        DbContext context,
        IModel model
    )
    {
        Context = context;
        _contextId = context.ContextId;
        _model = model;
    }

    /// <summary>Gets the borrowed host context, without opening it or binding any graph definition.</summary>
    internal DbContext Context => field
        ?? throw new InvalidOperationException("The graph context rental has not been captured.");

    /// <summary>Captures an operational rental before typed graph access or native session acquisition.</summary>
    internal static GraphContextRental Capture(
        DbContext context,
        IModel expectedModel
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(expectedModel);
        var rental = new GraphContextRental(context, expectedModel);
        rental.RequireModel(context.Model);

        return rental;
    }

    /// <summary>Rejects disposal, pool return and model replacement using the complete original context ID.</summary>
    /// <exception cref="GraphException">
    /// The original context rental has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    internal void Validate()
    {
        // WHY: Pooling reuses the same context object and model. The complete ID includes its rental lease.
        if (!_contextId.Equals(Context.ContextId))
        {
            throw Expired(null);
        }

        IModel model;

        try
        {
            // WHY: Model checks EF disposal even while its cached model exists, including a returned pooled context.
            model = Context.Model;
        }
        catch (ObjectDisposedException exception)
        {
            throw Expired(exception);
        }

        RequireModel(model);
    }

    private void RequireModel(
        IModel model
    )
    {
        if (!ReferenceEquals(_model, model))
        {
            throw new InvalidOperationException("The context's actual model differs from this graph binding.");
        }
    }

    private static GraphException Expired(
        Exception? innerException
    ) => new(GraphErrorCode.LifetimeExpired, "The original context rental has ended.", innerException);
}
