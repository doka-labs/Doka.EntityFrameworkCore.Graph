using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the complete EF command diagnostics contract without selecting a native observer.</summary>
internal abstract class GraphRelationalCommandDiagnosticsForwarder : IRelationalCommandDiagnosticsLogger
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
    public virtual bool ShouldLogSensitiveData() =>
        Inner.ShouldLogSensitiveData();

    /// <inheritdoc />
    public virtual bool ShouldLog(
        EventDefinitionBase definition
    ) =>
        Inner.ShouldLog(definition);

    /// <inheritdoc />
    public virtual void DispatchEventData(
        EventDefinitionBase definition,
        EventData eventData,
        bool diagnosticSourceEnabled,
        bool simpleLogEnabled
    ) =>
        Inner.DispatchEventData(definition, eventData, diagnosticSourceEnabled, simpleLogEnabled);

    /// <inheritdoc />
    public virtual bool NeedsEventData(
        EventDefinitionBase definition,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    ) =>
        Inner.NeedsEventData(definition, out diagnosticSourceEnabled, out simpleLogEnabled);

    /// <inheritdoc />
    public virtual bool NeedsEventData<TInterceptor>(
        EventDefinitionBase definition,
        out TInterceptor? interceptor,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    )
        where TInterceptor : class, IInterceptor =>
        Inner.NeedsEventData(definition, out interceptor, out diagnosticSourceEnabled, out simpleLogEnabled);

    /// <inheritdoc />
    public virtual InterceptionResult<DbCommand> CommandCreating(
        IRelationalConnection connection,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) =>
        Inner.CommandCreating(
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
    ) =>
        Inner.CommandCreated(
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
    ) =>
        Inner.CommandInitialized(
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
    public virtual InterceptionResult<DbDataReader> CommandReaderExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) =>
        Inner.CommandReaderExecuting(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

    /// <inheritdoc />
    public virtual InterceptionResult<object> CommandScalarExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) =>
        Inner.CommandScalarExecuting(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

    /// <inheritdoc />
    public virtual InterceptionResult<int> CommandNonQueryExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) =>
        Inner.CommandNonQueryExecuting(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult<DbDataReader>> CommandReaderExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandReaderExecutingAsync(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult<object>> CommandScalarExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandScalarExecutingAsync(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult<int>> CommandNonQueryExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandNonQueryExecutingAsync(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual DbDataReader CommandReaderExecuted(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DbDataReader methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) =>
        Inner.CommandReaderExecuted(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource);

    /// <inheritdoc />
    public virtual object? CommandScalarExecuted(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        object? methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) =>
        Inner.CommandScalarExecuted(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource);

    /// <inheritdoc />
    public virtual int CommandNonQueryExecuted(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        int methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) =>
        Inner.CommandNonQueryExecuted(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource);

    /// <inheritdoc />
    public virtual ValueTask<DbDataReader> CommandReaderExecutedAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DbDataReader methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandReaderExecutedAsync(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual ValueTask<object?> CommandScalarExecutedAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        object? methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandScalarExecutedAsync(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual ValueTask<int> CommandNonQueryExecutedAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        int methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandNonQueryExecutedAsync(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual void CommandError(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        Exception exception,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) =>
        Inner.CommandError(
            connection,
            command,
            logCommandText,
            context,
            executeMethod,
            commandId,
            connectionId,
            exception,
            startTime,
            duration,
            commandSource);

    /// <inheritdoc />
    public virtual Task CommandErrorAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        Exception exception,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandErrorAsync(
            connection,
            command,
            logCommandText,
            context,
            executeMethod,
            commandId,
            connectionId,
            exception,
            startTime,
            duration,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual void CommandCanceled(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    ) =>
        Inner.CommandCanceled(
            connection,
            command,
            logCommandText,
            context,
            executeMethod,
            commandId,
            connectionId,
            startTime,
            duration,
            commandSource);

    /// <inheritdoc />
    public virtual Task CommandCanceledAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) =>
        Inner.CommandCanceledAsync(
            connection,
            command,
            logCommandText,
            context,
            executeMethod,
            commandId,
            connectionId,
            startTime,
            duration,
            commandSource,
            cancellationToken);

    /// <inheritdoc />
    public virtual InterceptionResult DataReaderDisposing(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime,
        TimeSpan duration
    ) =>
        Inner.DataReaderDisposing(
            connection,
            command,
            dataReader,
            commandId,
            recordsAffected,
            readCount,
            startTime,
            duration);

    /// <inheritdoc />
    public virtual InterceptionResult DataReaderClosing(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime
    ) =>
        Inner.DataReaderClosing(
            connection,
            command,
            dataReader,
            commandId,
            recordsAffected,
            readCount,
            startTime);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult> DataReaderClosingAsync(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime
    ) =>
        Inner.DataReaderClosingAsync(
            connection,
            command,
            dataReader,
            commandId,
            recordsAffected,
            readCount,
            startTime);

    /// <inheritdoc />
    public virtual bool ShouldLogCommandCreate(
        DateTimeOffset now
    ) =>
        Inner.ShouldLogCommandCreate(now);

    /// <inheritdoc />
    public virtual bool ShouldLogCommandExecute(
        DateTimeOffset now
    ) =>
        Inner.ShouldLogCommandExecute(now);

    /// <inheritdoc />
    public virtual bool ShouldLogDataReaderClose(
        DateTimeOffset now
    ) =>
        Inner.ShouldLogDataReaderClose(now);

    /// <inheritdoc />
    public virtual bool ShouldLogDataReaderDispose(
        DateTimeOffset now
    ) =>
        Inner.ShouldLogDataReaderDispose(now);
}
