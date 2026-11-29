namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes Graph translation without changing Host service replacement options.</summary>
internal static class GraphRelationalPagingServices
{
    internal static void Install(
        IServiceCollection services,
        Assembly nativeAssembly,
        Type? factoryType = null,
        Func<IServiceProvider, IQueryTranslationPostprocessorFactory,
            IQueryTranslationPostprocessorFactory>? decorate = null
    )
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(OriginalCompilationDescriptor)))
        {
            return;
        }

        var originals = services
            .Where(descriptor => !descriptor.IsKeyedService
                && descriptor.ServiceType == typeof(IQueryCompilationContextFactory))
            .ToArray();

        if (originals is not [{ Lifetime: ServiceLifetime.Scoped } original])
        {
            throw new InvalidOperationException("Graph paging requires one scoped native query compilation factory.");
        }

        // WHY: Dependency records keep EF's required original registration shape through later core registrations.
        services.Remove(original);
        services.AddSingleton(
            new OriginalCompilationDescriptor(
                original,
                nativeAssembly,
                decorate
                ?? (static (provider, inner) => new GraphRelationalPagingPostprocessorFactory(provider, inner))));

        services.Add(
            ServiceDescriptor.Describe(
                typeof(IQueryCompilationContextFactory),
                factoryType ?? typeof(GraphRelationalPagingCompilationContextFactory),
                original.Lifetime));

        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IMethodCallTranslatorPlugin,
                GraphRelationalPagingComparisonPlugin>());

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IEvaluatableExpressionFilterPlugin,
                OffsetEvaluationFilter>());
    }

    internal static ServiceDescriptor OriginalCompilation(
        IServiceProvider services
    ) => services.GetRequiredService<OriginalCompilationDescriptor>()
        .Descriptor;

    internal static Assembly ResolveNativeAssembly(
        IServiceProvider services
    ) => services.GetRequiredService<OriginalCompilationDescriptor>()
        .NativeAssembly;

    internal static IQueryTranslationPostprocessorFactory Postprocessor(
        IServiceProvider services,
        IQueryTranslationPostprocessorFactory inner
    ) => services
        .GetRequiredService<OriginalCompilationDescriptor>()
        .Decorate(services, inner);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OffsetEvaluationFilter : IEvaluatableExpressionFilterPlugin
    {
        public bool IsEvaluatableExpression(
            Expression expression
        ) => expression is not MethodCallExpression call
            || call.Method.DeclaringType != typeof(GraphPagingQuery)
            || call.Method.Name != nameof(GraphPagingQuery.NativeOffset);
    }

    private sealed record OriginalCompilationDescriptor(
        ServiceDescriptor Descriptor,
        Assembly NativeAssembly,
        Func<IServiceProvider, IQueryTranslationPostprocessorFactory, IQueryTranslationPostprocessorFactory> Decorate
    );
}
