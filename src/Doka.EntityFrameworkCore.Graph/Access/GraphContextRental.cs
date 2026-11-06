namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one borrowed context rental and its actual model without owning either lifetime.</summary>
internal readonly struct GraphContextRental
{
    private readonly DbContextId _contextId;
    private readonly IModel _model;
    private readonly DbContext? _context;

    private GraphContextRental(
        DbContext context,
        IModel model
    )
    {
        _context = context;
        _contextId = context.ContextId;
        _model = model;
    }

    /// <summary>Gets the borrowed host context, without opening it or binding any graph definition.</summary>
    internal DbContext Context => _context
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
        rental.Validate();

        return rental;
    }

    /// <summary>Rejects disposal, pool return and model replacement using the complete original context ID.</summary>
    internal void Validate()
    {
        // WHY: Pooling reuses the same context object and model. The complete ID includes its rental lease.
        if (!_contextId.Equals(Context.ContextId))
        {
            throw new ObjectDisposedException(nameof(GraphAccess), "The original context rental has ended.");
        }

        // WHY: Model checks EF disposal even while its cached model exists, including a returned pooled context.
        if (!ReferenceEquals(_model, Context.Model))
        {
            throw new InvalidOperationException("The context's actual model differs from this graph binding.");
        }
    }
}
