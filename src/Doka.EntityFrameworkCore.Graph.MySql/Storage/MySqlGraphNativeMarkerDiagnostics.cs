namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves final Host transaction aggregates while observing explicitly lent Graph markers.</summary>
/// <remarks>Ordinary diagnostics retain their actual aggregate, results and asynchronous ownership.</remarks>
internal sealed partial class MySqlGraphNativeMarkerDiagnostics
    : IGraphHostProofTransactionDiagnostics
{
    private readonly IServiceProvider _services;
    private MarkerCall? _call;

    public MySqlGraphNativeMarkerDiagnostics(
        IServiceProvider services
    )
    {
        _services = services;
    }

    /// <summary>Gets the exact privately preserved original transaction logger.</summary>
    private IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> Original => field ??=
        GraphHostProofServiceRegistration
            .Original<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>(_services);

    /// <inheritdoc />
    public ILoggingOptions Options => Original.Options;

    /// <inheritdoc />
    public LoggingDefinitions Definitions => Original.Definitions;

    /// <inheritdoc />
    public ILogger Logger => Original.Logger;

    /// <inheritdoc />
    public DiagnosticSource DiagnosticSource => Original.DiagnosticSource;

    /// <inheritdoc />
    public IDbContextLogger DbContextLogger => Original.DbContextLogger;

    /// <inheritdoc />
    public IInterceptors? Interceptors => Original.Interceptors;

    /// <inheritdoc />
    public bool ShouldLogSensitiveData() => Original.ShouldLogSensitiveData();

    /// <inheritdoc />
    public bool ShouldLog(
        EventDefinitionBase definition
    ) => Original.ShouldLog(definition);

    /// <inheritdoc />
    public void DispatchEventData(
        EventDefinitionBase definition,
        EventData eventData,
        bool diagnosticSourceEnabled,
        bool simpleLogEnabled
    ) => Original.DispatchEventData(definition, eventData, diagnosticSourceEnabled, simpleLogEnabled);

    /// <inheritdoc />
    public bool NeedsEventData(
        EventDefinitionBase definition,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    ) => Original.NeedsEventData(definition, out diagnosticSourceEnabled, out simpleLogEnabled);

    /// <inheritdoc />
    public bool NeedsEventData<TInterceptor>(
        EventDefinitionBase definition,
        out TInterceptor? interceptor,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    )
        where TInterceptor : class, IInterceptor
    {
        var needed = Original.NeedsEventData(
            definition,
            out interceptor,
            out diagnosticSourceEnabled,
            out simpleLogEnabled);

        var call = Volatile.Read(ref _call);

        if (call is null
            || typeof(TInterceptor) != typeof(IDbTransactionInterceptor))
        {
            return needed;
        }

        // WHY: EF has already aggregated every injected and Host interceptor here. Wrapping this
        // final result preserves later Host registrations and observes their final suppression.
        // TInterceptor is IDbTransactionInterceptor here, checked above; a generic type parameter converts
        // only through object.
        interceptor = (TInterceptor)(object)new Forwarder(interceptor as IDbTransactionInterceptor, call);

        return true;
    }

    /// <summary>Lends one actual Scope marker invocation without creating transaction or model state.</summary>
    internal MarkerCall Observe(
        MySqlGraphMutationScope scope,
        MySqlGraphNativeMarkerAction action
    )
    {
        scope.Lease.ValidateNativeTransaction();
        var call = new MarkerCall(this, scope, action);

        if (Interlocked.CompareExchange(ref _call, call, null) is not null)
        {
            throw new InvalidOperationException("Await the actual native marker before observing another call.");
        }

        return call;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
