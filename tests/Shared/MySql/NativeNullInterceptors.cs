namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Defines the shared explicit Host profile with no interceptor aggregates or command callbacks.</summary>
internal sealed class NativeNullInterceptors : IInterceptors
{
    /// <summary>Creates the actual DI-selected Host interceptor service.</summary>
    public NativeNullInterceptors() { }

    /// <inheritdoc />
    public TInterceptor? Aggregate<TInterceptor>()
        where TInterceptor : class, IInterceptor => null;
}
