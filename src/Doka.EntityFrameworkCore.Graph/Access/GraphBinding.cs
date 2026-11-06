namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one borrowed context rental, its actual model and immutable host budget settings.</summary>
internal sealed class GraphBinding
{
    private readonly GraphContextRental _rental;

    private GraphBinding(
        DbContext context,
        IModel model,
        GraphModelDescriptor descriptor,
        GraphOptionsExtension options,
        GraphReferenceProvider referenceProvider
    )
    {
        _rental = GraphContextRental.Capture(context, model);
        Descriptor = descriptor;
        ReferenceProvider = referenceProvider;
        ReferenceDomain = new GraphReferenceDomain(descriptor.Identity, referenceProvider.CaptureAddress(context));
        QueryDefaults = options.QueryDefaults;
        QueryLimits = options.QueryLimits;
        QueryOptions = GraphQueryOptions.Resolve(null, QueryDefaults, QueryLimits);
    }

    /// <summary>Gets the host-owned context without transferring its lifetime or transaction ownership.</summary>
    internal DbContext Context => _rental.Context;

    /// <summary>Gets the same captured rental for native consumers that do not need typed graph access.</summary>
    internal GraphContextRental Rental => _rental;

    internal GraphModelDescriptor Descriptor { get; }
    internal GraphReferenceProvider ReferenceProvider { get; }
    internal GraphReferenceDomain ReferenceDomain { get; }
    internal GraphQueryOptions? QueryDefaults { get; }
    internal GraphQueryOptions? QueryLimits { get; }
    internal GraphQueryOptions QueryOptions { get; }

    /// <summary>Qualifies the actual context scope and finalized model before publishing an access object.</summary>
    internal static GraphBinding Create(
        DbContext context,
        Type accessType
    )
    {
        var model = context.Model;

        if (!ReferenceEquals(
            context.GetService<ICurrentDbContext>()
                .Context,
            context))
        {
            throw new InvalidOperationException("The EF service scope belongs to another context.");
        }

        var options = context.GetService<IDbContextOptions>();
        var extension = options.FindExtension<GraphOptionsExtension>()
            ?? throw new InvalidOperationException(
                "Call UseGraphs() inside the matching native database-provider callback.");

        var policy = extension.ResolvePolicy(
            context.GetService<IEnumerable<IGraphProviderModelPolicy>>(),
            context.GetService<IDatabaseProvider>(),
            options);

        var descriptor = GraphModelMapping.Get(model, accessType);

        if (!string.Equals(descriptor.ProviderName, policy.ProviderName, StringComparison.Ordinal))
        {
            throw new GraphMappingException(
                "The graph model was not qualified for the context's selected native provider.");
        }

        var referenceProvider = extension.ResolveReferenceProvider(
            context.GetService<IEnumerable<GraphReferenceProvider>>(),
            policy.ProviderName);

        return new GraphBinding(context, model, descriptor, extension, referenceProvider);
    }

    /// <summary>Rejects disposed contexts and handles retained across a pool return and subsequent rental.</summary>
    internal void Validate() => _rental.Validate();

    /// <summary>Checks the original rental before inspecting the current configured native route.</summary>
    internal void ValidateReferenceAddress()
    {
        Validate();
        ReferenceProvider.ValidateAddress(Context, ReferenceDomain.StoreAddress);
    }
}
