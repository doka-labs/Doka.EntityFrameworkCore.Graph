namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    private sealed class HostInterceptor : DbConnectionInterceptor;

    private sealed class Participation : IDisposable
    {
        internal int Disposals { get; private set; }
        internal Exception? Failure { get; init; }

        public void Dispose()
        {
            Disposals++;

            if (Failure is { } failure)
            {
                throw failure;
            }
        }
    }

    public sealed class TestRegistration : IGraphHostProofRegistration
    {
        public string ProviderName => "Test.Provider";

        public void ApplyServices(
            IServiceCollection services
        ) => GraphHostProofServiceRegistration.WrapServices(services, GetType(), ProviderName);
    }

    // WHY: The test needs an open generic type to prove that it is rejected.
    // ReSharper disable UnusedTypeParameter
    private sealed class OpenRegistration<T> : IGraphHostProofRegistration

    // ReSharper restore UnusedTypeParameter
    {
        public string ProviderName => "Test.Provider";

        public void ApplyServices(
            IServiceCollection services
        ) => throw new NotSupportedException();
    }
}
