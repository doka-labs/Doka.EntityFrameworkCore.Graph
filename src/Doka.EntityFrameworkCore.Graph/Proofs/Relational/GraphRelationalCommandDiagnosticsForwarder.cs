namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the complete EF command diagnostics contract without selecting a native observer.</summary>
internal abstract partial class GraphRelationalCommandDiagnosticsForwarder : IRelationalCommandDiagnosticsLogger
{
    /// <summary>Gets the actual privately preserved original logger.</summary>
    protected abstract IRelationalCommandDiagnosticsLogger Inner { get; }

    /// <inheritdoc />
    public virtual ILoggingOptions Options => Inner.Options;

    /// <inheritdoc />
    public virtual LoggingDefinitions Definitions => Inner.Definitions;

    /// <inheritdoc />
    public virtual ILogger Logger => Inner.Logger;

    /// <inheritdoc />
    public virtual DiagnosticSource DiagnosticSource => Inner.DiagnosticSource;

    /// <inheritdoc />
    public virtual IDbContextLogger DbContextLogger => Inner.DbContextLogger;

    /// <inheritdoc />
    public virtual IInterceptors? Interceptors => Inner.Interceptors;

    /// <inheritdoc />
    public virtual bool ShouldLogSensitiveData() => Inner.ShouldLogSensitiveData();

    /// <inheritdoc />
    public virtual bool ShouldLog(
        EventDefinitionBase definition
    ) => Inner.ShouldLog(definition);

    /// <inheritdoc />
    public virtual void DispatchEventData(
        EventDefinitionBase definition,
        EventData eventData,
        bool diagnosticSourceEnabled,
        bool simpleLogEnabled
    ) => Inner.DispatchEventData(definition, eventData, diagnosticSourceEnabled, simpleLogEnabled);

    /// <inheritdoc />
    public virtual bool NeedsEventData(
        EventDefinitionBase definition,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    ) => Inner.NeedsEventData(definition, out diagnosticSourceEnabled, out simpleLogEnabled);

    /// <inheritdoc />
    public virtual bool NeedsEventData<TInterceptor>(
        EventDefinitionBase definition,
        out TInterceptor? interceptor,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    )
        where TInterceptor : class, IInterceptor => Inner.NeedsEventData(
        definition,
        out interceptor,
        out diagnosticSourceEnabled,
        out simpleLogEnabled);

    /// <inheritdoc />
    public virtual InterceptionResult<DbCommand> CommandCreating(
        IRelationalConnection connection,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) => Inner.CommandCreating(
        connection,
        commandMethod,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource);

    /// <inheritdoc />
    public virtual DbCommand CommandCreated(
        IRelationalConnection connection,
        DbCommand command,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) => Inner.CommandCreated(
        connection,
        command,
        commandMethod,
        context,
        commandId,
        connectionId,
        startTime,
        duration,
        commandSource);

    /// <inheritdoc />
    public virtual DbCommand CommandInitialized(
        IRelationalConnection connection,
        DbCommand command,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) => Inner.CommandInitialized(
        connection,
        command,
        commandMethod,
        context,
        commandId,
        connectionId,
        startTime,
        duration,
        commandSource);

    /// <inheritdoc />
    public virtual bool ShouldLogCommandCreate(
        DateTimeOffset now
    ) => Inner.ShouldLogCommandCreate(now);

    /// <inheritdoc />
    public virtual bool ShouldLogCommandExecute(
        DateTimeOffset now
    ) => Inner.ShouldLogCommandExecute(now);
}
